using System.Text.Json;
using Budgee.Application.Planning;
using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Savings;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;

namespace Budgee.Application.Savings;

public sealed record CreateSavingsGoal(string Name, long TargetMinor, DateOnly? TargetOn, long PlannedMinor = 0);
public sealed record EditSavingsGoal(string Name, long TargetMinor, DateOnly? TargetOn, long PlannedMinor, SavingsGoalStatus Status);
public sealed record RecordSavingsContribution(long AmountMinor, string? Reason = null);
public sealed record CorrectSavingsContribution(long AmountMinor, string Reason);
public sealed record SavingsGoalView(Guid Id, string Name, long TargetMinor, DateOnly? TargetOn,
    SavingsGoalStatus Status, long PlannedMinor, long SavedMinor, long RemainingMinor);
public sealed record SavingsPreview(long CurrentSafeToSpendMinor, long AfterSafeToSpendMinor,
    long CurrentSuggestedSavingsMinor, long AfterSuggestedSavingsMinor, long ReleasedProtectionMinor,
    IReadOnlyList<Shortage> Shortages);

public sealed class SavingsService(IBudgetStore store, BudgetService budget, ICurrentUser user, TimeProvider clock)
{
    private static RuleViolation Missing() => new("NOT_FOUND", "Savings goal or contribution not found.", 404);
    private void Audit(string action, Guid id, object detail) => store.Add(new AuditEvent {
        UserId = user.Id, Action = action, EntityId = id, CreatedAt = clock.GetUtcNow(),
        DataJson = JsonSerializer.Serialize(detail)
    });
    private async Task<long> Saved(Guid goalId, CancellationToken ct) =>
        (await store.List<SavingsContribution>(c => c.GoalId == goalId, ct)).Sum(c => c.AmountMinor);
    private static SavingsGoalView View(SavingsGoal goal, long saved) => new(goal.Id, goal.Name,
        goal.TargetMinor, goal.TargetOn, goal.Status, goal.PlannedMinor, saved, goal.TargetMinor - saved);
    private void ValidateDate(DateOnly? date) => Rules.Require(date is null ||
        date >= budget.Today && date <= budget.Today.AddYears(20), "INVALID_DATE", "Choose a future target date within 20 years.");

    public async Task<IReadOnlyList<SavingsGoalView>> Goals(CancellationToken ct)
    {
        var goals = await store.List<SavingsGoal>(ct: ct);
        var contributions = await store.List<SavingsContribution>(ct: ct);
        return goals.OrderBy(g => g.CreatedAt).ThenBy(g => g.Id)
            .Select(g => View(g, contributions.Where(c => c.GoalId == g.Id).Sum(c => c.AmountMinor))).ToList();
    }
    public async Task<SavingsGoalView> Goal(Guid id, CancellationToken ct)
    {
        var goal = await store.Find<SavingsGoal>(id, ct) ?? throw Missing();
        return View(goal, await Saved(id, ct));
    }
    public async Task<SavingsGoalView> Create(CreateSavingsGoal input, CancellationToken ct)
    {
        var wallet = await budget.Wallet(ct);
        var name = Rules.Name(input.Name); Rules.Money(input.TargetMinor, true); Rules.Money(input.PlannedMinor);
        Rules.Require(input.PlannedMinor <= input.TargetMinor, "INVALID_ALLOCATION", "Planned savings exceed the target.");
        var active = await store.List<SavingsGoal>(g => g.Status == SavingsGoalStatus.Active, ct);
        Rules.Require(checked(wallet.PlannedSavingsMinor + active.Sum(g => g.PlannedMinor) + input.PlannedMinor) <= Rules.MaximumAmount,
            "INVALID_ALLOCATION", "Total planned savings exceed the supported amount.");
        ValidateDate(input.TargetOn);
        var goal = new SavingsGoal { UserId = user.Id, Name = name, TargetMinor = input.TargetMinor,
            TargetOn = input.TargetOn, PlannedMinor = input.PlannedMinor, CreatedAt = clock.GetUtcNow() };
        store.Add(goal); Audit("SavingsGoalCreated", goal.Id, new { goal.TargetMinor, goal.PlannedMinor });
        return View(goal, 0);
    }
    public async Task<SavingsGoalView> Edit(Guid id, EditSavingsGoal input, CancellationToken ct)
    {
        var goal = await store.Find<SavingsGoal>(id, ct) ?? throw Missing();
        var saved = await Saved(id, ct);
        var name = Rules.Name(input.Name); Rules.Money(input.TargetMinor, true); Rules.Money(input.PlannedMinor);
        Rules.Require(Enum.IsDefined(input.Status), "INVALID_STATUS", "Choose active, suspended, or archived.");
        Rules.Require(input.TargetMinor >= saved && input.PlannedMinor <= input.TargetMinor - saved,
            "INVALID_ALLOCATION", "Target and planned savings must cover recorded progress.", 409);
        if (input.Status == SavingsGoalStatus.Active)
        {
            var wallet = await budget.Wallet(ct);
            var others = await store.List<SavingsGoal>(g => g.Id != id && g.Status == SavingsGoalStatus.Active, ct);
            Rules.Require(checked(wallet.PlannedSavingsMinor + others.Sum(g => g.PlannedMinor) + input.PlannedMinor) <= Rules.MaximumAmount,
                "INVALID_ALLOCATION", "Total planned savings exceed the supported amount.");
        }
        ValidateDate(input.TargetOn);
        var before = View(goal, saved);
        goal.Name = name; goal.TargetMinor = input.TargetMinor; goal.TargetOn = input.TargetOn;
        goal.PlannedMinor = input.PlannedMinor; goal.Status = input.Status;
        Audit("SavingsGoalEdited", id, new { before, after = View(goal, saved) });
        return View(goal, saved);
    }
    public async Task<SavingsPreview> PreviewSuspension(Guid id, CancellationToken ct)
    {
        var goal = await store.Find<SavingsGoal>(id, ct) ?? throw Missing();
        var forecast = await budget.Forecast(budget.Today.AddDays(90), ct);
        var released = goal.Status == SavingsGoalStatus.Active ? goal.PlannedMinor : 0;
        var b = forecast.Breakdown;
        var afterProtected = checked(b.ReservedMinor + b.EssentialsMinor + b.DebtMinimumsMinor +
            b.OtherExpensesMinor + b.BufferMinor + b.PlannedSavingsMinor - released);
        var afterSafe = Math.Max(0, checked(forecast.ConfirmedAvailableMinor - afterProtected));
        var afterSuggested = forecast.Shortages.Count > 0 ? 0 :
            Math.Min(afterSafe, Math.Max(0, forecast.LowestProjectedBalanceMinor - b.BufferMinor - (b.PlannedSavingsMinor - released)));
        return new(forecast.SafeToSpendMinor, afterSafe, forecast.SuggestedSavingsMinor,
            afterSuggested, released, forecast.Shortages);
    }
    public async Task<SavingsGoalView> Contribute(Guid id, RecordSavingsContribution input, CancellationToken ct)
    {
        var goal = await store.Find<SavingsGoal>(id, ct) ?? throw Missing();
        Rules.Require(goal.Status != SavingsGoalStatus.Archived, "GOAL_ARCHIVED", "Archived goals cannot receive contributions.", 409);
        Rules.Money(input.AmountMinor, true);
        var saved = await Saved(id, ct);
        Rules.Require(input.AmountMinor <= goal.TargetMinor - saved, "TARGET_EXCEEDED", "Contribution exceeds the remaining target.", 409);
        var forecast = await budget.Forecast(budget.Today.AddDays(90), ct);
        var consumed = goal.Status == SavingsGoalStatus.Active ? Math.Min(input.AmountMinor, goal.PlannedMinor) : 0;
        Rules.Require(forecast.Shortages.Count == 0 && input.AmountMinor <= checked(forecast.SafeToSpendMinor + consumed),
            "PROTECTED_CASH", "Contribution exceeds cash available after protected commitments.", 409);
        var wallet = await budget.Wallet(ct);
        wallet.AvailableMinor = Rules.Ledger(checked(wallet.AvailableMinor - input.AmountMinor));
        goal.PlannedMinor -= consumed;
        var contribution = new SavingsContribution { UserId = user.Id, GoalId = id,
            AmountMinor = input.AmountMinor, PlannedConsumedMinor = consumed,
            Reason = input.Reason?.Trim() ?? "", ConfirmedAt = clock.GetUtcNow() };
        Rules.Require(contribution.Reason.Length <= 300, "INVALID_REASON", "Use 300 characters or fewer.");
        store.Add(contribution); Audit("SavingsContributionRecorded", contribution.Id,
            new { id, input.AmountMinor, consumed, availableMinor = wallet.AvailableMinor });
        return View(goal, checked(saved + input.AmountMinor));
    }
    public async Task<SavingsGoalView> Correct(Guid contributionId, CorrectSavingsContribution input, CancellationToken ct)
    {
        var original = await store.Find<SavingsContribution>(contributionId, ct) ?? throw Missing();
        Rules.Require(original.OriginalContributionId is null && original.AmountMinor > 0,
            "INVALID_CORRECTION", "Choose an original contribution.", 409);
        Rules.Money(input.AmountMinor, true);
        var reason = Rules.Name(input.Reason);
        var corrections = await store.List<SavingsContribution>(c => c.OriginalContributionId == contributionId, ct);
        Rules.Require(input.AmountMinor <= original.AmountMinor + corrections.Sum(c => c.AmountMinor),
            "EXCESS_CORRECTION", "Corrections cannot exceed the contribution.", 409);
        var goal = await store.Find<SavingsGoal>(original.GoalId, ct) ?? throw Missing();
        var saved = await Saved(goal.Id, ct);
        var potential = Math.Min(input.AmountMinor, original.PlannedConsumedMinor - corrections.Sum(c => c.PlannedConsumedMinor));
        var restored = goal.Status == SavingsGoalStatus.Active
            ? Math.Min(potential, Math.Max(0, goal.TargetMinor - (saved - input.AmountMinor) - goal.PlannedMinor)) : 0;
        var wallet = await budget.Wallet(ct);
        wallet.AvailableMinor = Rules.Ledger(checked(wallet.AvailableMinor + input.AmountMinor));
        goal.PlannedMinor = Rules.Money(checked(goal.PlannedMinor + restored));
        var correction = new SavingsContribution { UserId = user.Id, GoalId = goal.Id,
            OriginalContributionId = contributionId, AmountMinor = -input.AmountMinor,
            PlannedConsumedMinor = restored, Reason = reason, ConfirmedAt = clock.GetUtcNow() };
        store.Add(correction); Audit("SavingsContributionCorrected", correction.Id,
            new { originalId = contributionId, input.AmountMinor, restored, availableMinor = wallet.AvailableMinor });
        return View(goal, checked(saved - input.AmountMinor));
    }
    public async Task<IReadOnlyList<SavingsContribution>> History(Guid id, CancellationToken ct)
    {
        _ = await store.Find<SavingsGoal>(id, ct) ?? throw Missing();
        return (await store.List<SavingsContribution>(c => c.GoalId == id, ct))
            .OrderBy(c => c.ConfirmedAt).ThenBy(c => c.Id).ToList();
    }
}
