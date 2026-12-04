using Budgee.Application.Planning;
using Budgee.Application.Shared;
using Budgee.Domain.Milestones;
using Budgee.Domain.Obligations;
using Budgee.Domain.Savings;
using Budgee.Domain.Shared;

namespace Budgee.Application.Milestones;

public sealed record MilestonePreferences(bool Enabled);
public sealed record MilestoneView(Guid Id, string Code, string Title, Guid? SubjectId, DateOnly EarnedOn);
public sealed record MilestoneSummary(bool Enabled, bool Paused, string? PausedReason, MilestoneProgress Progress,
    IReadOnlyList<MilestoneView> Earned, IReadOnlyList<string> Rules);
public sealed record MilestoneEvaluation(int Awarded, int Restored, int Withdrawn, bool Paused);

public sealed class MilestoneService(IBudgetStore store, BudgetService budget, ICurrentUser user, TimeProvider clock)
{
    public async Task<MilestonePreferences> Preferences(CancellationToken ct) =>
        new((await store.List<MilestoneSettings>(ct: ct)).SingleOrDefault()?.Enabled ?? true);

    public async Task<MilestonePreferences> Update(MilestonePreferences input, CancellationToken ct)
    {
        var settings = (await store.List<MilestoneSettings>(ct: ct)).SingleOrDefault();
        if (settings is null) store.Add(settings = new MilestoneSettings { UserId = user.Id });
        settings.Enabled = input.Enabled;
        settings.UpdatedAt = clock.GetUtcNow();
        return input;
    }

    // Facts come only from confirmed records. Reversed or fully refunded payments and
    // corrected contributions no longer count, so progress follows corrections.
    public async Task<(MilestoneFacts Facts, MilestoneProgress Progress)> Facts(CancellationToken ct)
    {
        var payments = await store.List<Payment>(ct: ct);
        var corrected = (await store.List<PaymentCorrection>(ct: ct)).GroupBy(c => c.OriginalPaymentId)
            .ToDictionary(g => g.Key, g => g.Sum(c => c.AmountMinor));
        var effective = payments.Where(p => p.AmountMinor - corrected.GetValueOrDefault(p.Id) > 0).ToList();
        var lastPaidOn = effective.GroupBy(p => p.ObligationId).ToDictionary(g => g.Key, g => g.Max(p => p.ActualOn));
        var obligations = await store.List<Obligation>(o => !o.IsCancelled, ct);
        // Additional (optional) debt repayments are excluded: they are never rewarded as such.
        var onTime = obligations.Count(o => o.Kind != ObligationKind.DebtAdditional && o.AmountMinor > 0
            && o.PaidMinor >= o.AmountMinor && lastPaidOn.TryGetValue(o.Id, out var on) && on <= o.DueOn);
        var paidDebtIds = obligations.Where(o => o.DebtId is not null && lastPaidOn.ContainsKey(o.Id))
            .Select(o => o.DebtId!.Value).ToHashSet();
        var debts = await store.List<Debt>(ct: ct);
        var cleared = debts.Where(d => d.BalanceMinor == 0 && paidDebtIds.Contains(d.Id)).Select(d => d.Id).OrderBy(x => x).ToList();
        var contributions = await store.List<SavingsContribution>(ct: ct);
        var contributionCorrections = contributions.Where(c => c.OriginalContributionId is not null)
            .GroupBy(c => c.OriginalContributionId!.Value).ToDictionary(g => g.Key, g => g.Sum(c => c.AmountMinor));
        var contributionCount = contributions.Count(c => c.OriginalContributionId is null
            && c.AmountMinor + contributionCorrections.GetValueOrDefault(c.Id) > 0);
        var goals = await store.List<SavingsGoal>(g => g.Status != SavingsGoalStatus.Archived, ct);
        var saved = contributions.GroupBy(c => c.GoalId).ToDictionary(g => g.Key, g => g.Sum(c => c.AmountMinor));
        var reached = goals.Where(g => g.TargetMinor > 0 && saved.GetValueOrDefault(g.Id) >= g.TargetMinor).Select(g => g.Id).OrderBy(x => x).ToList();
        var hasShortage = (await budget.Forecast(budget.Today.AddDays(30), ct)).Shortages.Count > 0;
        var facts = new MilestoneFacts(onTime, cleared, contributionCount, reached, hasShortage);
        var progress = new MilestoneProgress(onTime, MilestoneRules.Next(MilestoneRules.OnTimeTargets, onTime),
            cleared.Count, debts.Count(d => d.BalanceMinor > 0), contributionCount,
            MilestoneRules.Next(MilestoneRules.ContributionTargets, contributionCount), reached.Count, goals.Count);
        return (facts, progress);
    }

    // Idempotent: one row per dedup key; retries and reruns change nothing further.
    public async Task<MilestoneEvaluation> Evaluate(CancellationToken ct)
    {
        var (facts, _) = await Facts(ct);
        var existing = (await store.List<Milestone>(ct: ct)).ToDictionary(m => m.DedupKey);
        var qualifying = MilestoneRules.Qualifying(facts).ToDictionary(k => k.DedupKey);
        int awarded = 0, restored = 0, withdrawn = 0;
        var now = clock.GetUtcNow();
        // Corrections: an acknowledgement whose verified basis is gone is withdrawn quietly.
        foreach (var m in existing.Values.Where(m => m.WithdrawnAt is null && !qualifying.ContainsKey(m.DedupKey)))
        {
            m.WithdrawnAt = now; withdrawn++;
        }
        var paused = !MilestoneRules.Awardable(facts);
        if (!paused && (await Preferences(ct)).Enabled)
        {
            foreach (var key in qualifying.Values)
            {
                if (existing.TryGetValue(key.DedupKey, out var m))
                {
                    if (m.WithdrawnAt is not null) { m.WithdrawnAt = null; restored++; }
                    continue;
                }
                store.Add(new Milestone { UserId = user.Id, Code = key.Code, DedupKey = key.DedupKey, SubjectId = key.SubjectId,
                    EarnedOn = budget.Today, CreatedAt = now });
                awarded++;
            }
        }
        return new(awarded, restored, withdrawn, paused);
    }

    public async Task<MilestoneSummary> Summary(CancellationToken ct)
    {
        var prefs = await Preferences(ct);
        var (facts, progress) = await Facts(ct);
        var earned = prefs.Enabled
            ? (await store.List<Milestone>(m => m.WithdrawnAt == null, ct)).OrderByDescending(m => m.EarnedOn).ThenBy(m => m.DedupKey).ToList()
            : [];
        var subjects = earned.Where(m => m.SubjectId is not null).Select(m => m.SubjectId!.Value).ToHashSet();
        var names = new Dictionary<Guid, string>();
        if (subjects.Count > 0)
        {
            foreach (var d in await store.List<Debt>(d => subjects.Contains(d.Id), ct)) names[d.Id] = d.Name;
            foreach (var g in await store.List<SavingsGoal>(g => subjects.Contains(g.Id), ct)) names[g.Id] = g.Name;
        }
        var paused = !MilestoneRules.Awardable(facts);
        return new(prefs.Enabled, paused,
            paused ? "An upcoming bill or minimum payment is not fully covered. New milestones wait until your plan covers it, so focus there first." : null,
            progress,
            earned.Select(m => new MilestoneView(m.Id, m.Code,
                MilestoneRules.Title(m.DedupKey, m.SubjectId is { } id ? names.GetValueOrDefault(id) : null), m.SubjectId, m.EarnedOn)).ToList(),
            ["Milestones count actions, such as bills paid by their due date and savings contributions, never how much you earn or pay.",
             "Extra debt repayments are not rewarded on their own, and nothing new is awarded while a bill or minimum payment is short.",
             "Reversed or corrected records stop counting. Progress updates quietly, with no penalties.",
             "Milestones are private to you. There are no rankings or streaks."]);
    }
}
