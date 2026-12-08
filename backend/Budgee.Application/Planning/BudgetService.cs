using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Cards;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
using Budgee.Domain.Savings;
using System.Text.Json;
namespace Budgee.Application.Planning;

public sealed record CreateWallet(long AvailableMinor, long BufferMinor, long PlannedSavingsMinor);
public sealed record UpdateWalletPreferences(long BufferMinor, long PlannedSavingsMinor, string? Currency = null, string? Timezone = null);
public sealed record AdjustAvailableCash(long AvailableMinor, string Reason);
public sealed record CreateIncome(string Name, long AmountMinor, DateOnly FirstOn, Frequency Frequency, bool IsPayday = true);
public sealed record ReceiveIncome(long? ActualAmountMinor = null, DateOnly? ReceivedOn = null);
public sealed record EditIncomeSource(string Name, long AmountMinor, bool Active = true, bool? IsPayday = null);
public sealed record EditIncomeEvent(long AmountMinor, DateOnly ExpectedOn);
public sealed record CreateExpense(string Name, long AmountMinor, DateOnly FirstOn, Frequency Frequency, bool Essential, string Category = "Other", bool IsVariable = false);
public sealed record ChangeFutureExpense(long AmountMinor, bool Essential, string Category, bool IsVariable);
public sealed record CreateBill(string Name, string Category, long AmountMinor, DateOnly FirstOn, Frequency Frequency, bool IsVariable = false);
public sealed record ChangeFutureBill(long AmountMinor, string Category, bool IsVariable);
public sealed record BillSummary(Guid Id, Guid SeriesId, string Name, string Category, long AmountMinor, bool IsVariable, Frequency Frequency,
    bool Active, Guid? NextId, DateOnly? NextDueOn, long NextRemainingMinor, Guid? LastPaidId, DateOnly? LastPaidOn, int OverdueCount);
public sealed record CreateDebt(string Name, long BalanceMinor, long MinimumMinor, int? AnnualRateBps, DateOnly DueOn, string Type = "Other", Frequency Frequency = Frequency.Once,
    DateOnly? EndsOn = null, long? EndFeeMinor = null, string? EndFeeLabel = null, bool EndFeeReplacesLast = false);
public sealed record ChangeFutureDebt(long MinimumMinor, DateOnly DueOn, int? AnnualRateBps, string Type, Frequency Frequency,
    DateOnly? EndsOn = null, long? EndFeeMinor = null, string? EndFeeLabel = null, bool EndFeeReplacesLast = false);
public sealed record CorrectDebtBalance(long NewBalanceMinor, string Reason);
public sealed record ConfirmPayment(long AmountMinor, long? PrincipalMinor = null, long? InterestMinor = null, long? FeesMinor = null, bool AllocationUnknown = false,
    bool ReportedActual = false, DateOnly? ActualOn = null, string? Reason = null, string? Reference = null);
public sealed record ConfirmExtraDebtPayment(long AmountMinor, long? PrincipalMinor = null, long? InterestMinor = null, long? FeesMinor = null, bool AllocationUnknown = false, DateOnly? ActualOn = null);
public sealed record ReversePayment(string Reason);
public sealed record CorrectPayment(CorrectionKind Kind, long AmountMinor, long? PrincipalMinor, string Reason);
public sealed record SetReservation(long AmountMinor);
public sealed record MutationResult(Guid Id);
public sealed record SavePlannedPayment(string? Name, long TargetMinor, DateOnly TargetOn, SetAsideMode Mode = SetAsideMode.Even, long? FixedMinor = null,
    Guid? DebtId = null, Guid? ObligationId = null);
public sealed record CompletePlannedPayment(long? AmountMinor = null, long? PrincipalMinor = null, long? InterestMinor = null, long? FeesMinor = null,
    bool AllocationUnknown = false, DateOnly? ActualOn = null);
public sealed record PlannedPaymentView(Guid Id, string Name, string TargetKind, Guid? DebtId, Guid? ObligationId, string? TargetName,
    long TargetMinor, DateOnly TargetOn, DateOnly StartOn, SetAsideMode Mode, long? FixedMinor, PlannedPaymentStatus Status,
    long AccumulatedMinor, long RemainingMinor, bool FixedFallsShort, IReadOnlyList<SetAsideSlot> Slots, long? InterestSavedMinor,
    Guid? PaymentId, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt);
public sealed record HorizonExtension(int IncomeAdded, int ExpensesAdded, int DebtMinimumsAdded);

public sealed class BudgetService(IBudgetStore store, ICurrentUser user, TimeProvider clock)
{
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);
    public async Task<Wallet> Wallet(CancellationToken ct = default) => (await store.List<Wallet>(ct: ct)).SingleOrDefault()
        ?? throw new RuleViolation("SETUP_REQUIRED", "Set up your confirmed available money first.", 409);
    private void Audit(string action, Guid id) => store.Add(new AuditEvent { UserId = user.Id, Action = action, EntityId = id, CreatedAt = clock.GetUtcNow() });
    private void FutureDate(DateOnly date) => Rules.Require(date >= Today && date <= Today.AddDays(366), "INVALID_DATE", "Choose a date from today through the next year.");

    public async Task<MutationResult> CreateWallet(CreateWallet input, CancellationToken ct)
    {
        Rules.Money(input.AvailableMinor); Rules.Money(input.BufferMinor); Rules.Money(input.PlannedSavingsMinor);
        Rules.Require(!(await store.List<Wallet>(ct: ct)).Any(), "PROFILE_EXISTS", "Your opening balance is already recorded.", 409);
        var wallet = new Wallet { UserId = user.Id, AvailableMinor = input.AvailableMinor, BufferMinor = input.BufferMinor, PlannedSavingsMinor = input.PlannedSavingsMinor };
        store.Add(wallet); Audit("WalletCreated", wallet.Id); return new(wallet.Id);
    }
    public async Task<MutationResult> UpdatePreferences(UpdateWalletPreferences input, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        Rules.Money(input.BufferMinor); Rules.Money(input.PlannedSavingsMinor);
        Rules.Require((input.Currency is null or "PHP") && (input.Timezone is null or "Asia/Manila"),
            "UNSUPPORTED_PREFERENCES", "Budgee currently supports PHP and Asia/Manila. Existing amounts and dates are unchanged.");
        var before = new { wallet.BufferMinor, wallet.PlannedSavingsMinor };
        wallet.BufferMinor = input.BufferMinor;
        wallet.PlannedSavingsMinor = input.PlannedSavingsMinor;
        store.Add(new AuditEvent
        {
            UserId = user.Id, Action = "WalletPreferencesUpdated", EntityId = wallet.Id,
            CreatedAt = clock.GetUtcNow(),
            DataJson = JsonSerializer.Serialize(new
            {
                before,
                after = new { wallet.BufferMinor, wallet.PlannedSavingsMinor }
            })
        });
        return new(wallet.Id);
    }
    public async Task<MutationResult> AdjustAvailableCash(AdjustAvailableCash input, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        Rules.Money(input.AvailableMinor);
        var reason = input.Reason?.Trim() ?? "";
        Rules.Require(reason.Length is >= 3 and <= 300, "INVALID_REASON", "Enter a reason of 3 to 300 characters.");
        Rules.Require(input.AvailableMinor != wallet.AvailableMinor, "NO_CHANGE", "The new available cash must be different from the current amount.");
        var previous = wallet.AvailableMinor;
        wallet.AvailableMinor = input.AvailableMinor;
        store.Add(new AuditEvent
        {
            UserId = user.Id, Action = "AvailableCashAdjusted", EntityId = wallet.Id,
            CreatedAt = clock.GetUtcNow(), Reason = reason,
            DataJson = JsonSerializer.Serialize(new { previousAvailableMinor = previous, newAvailableMinor = wallet.AvailableMinor })
        });
        return new(wallet.Id);
    }
    public async Task<MutationResult> CreateIncome(CreateIncome input, CancellationToken ct)
    {
        await Wallet(ct); var name = Rules.Name(input.Name); Rules.Money(input.AmountMinor, true); FutureDate(input.FirstOn);
        var seriesId = Guid.NewGuid();
        foreach (var date in Recurrence.Expand(input.FirstOn, input.Frequency, Today.AddDays(366)))
            store.Add(new IncomeEvent { UserId = user.Id, SourceId = seriesId, Name = name, AmountMinor = input.AmountMinor, ExpectedOn = date, AnchorOn = input.FirstOn, Frequency = input.Frequency, IsPayday = input.IsPayday });
        Audit("IncomeScheduled", seriesId); return new(seriesId);
    }
    public async Task<MutationResult> CreateExpense(CreateExpense input, CancellationToken ct) => await CreateExpense(input, ct, isBill: false);
    private async Task<MutationResult> CreateExpense(CreateExpense input, CancellationToken ct, bool isBill)
    {
        await Wallet(ct); var name = Rules.Name(input.Name); Rules.Money(input.AmountMinor, true); FutureDate(input.FirstOn);
        var category = Rules.Name(input.Category);
        var seriesId = Guid.NewGuid();
        foreach (var date in Recurrence.Expand(input.FirstOn, input.Frequency, Today.AddDays(366)))
            store.Add(new Obligation
            {
                UserId = user.Id,
                SeriesId = seriesId,
                Name = name,
                AmountMinor = input.AmountMinor,
                DueOn = date,
                Kind = input.Essential ? ObligationKind.EssentialExpense : ObligationKind.OtherExpense,
                Category = category, IsVariable = input.IsVariable, IsBill = isBill
            });
        Audit(isBill ? "BillScheduled" : "ExpenseScheduled", seriesId); return new(seriesId);
    }
    // BG-62: bills and obligations are essential scheduled payments kept apart from debts and everyday expenses.
    public async Task<MutationResult> CreateBill(CreateBill input, CancellationToken ct)
    {
        var category = BillCategory(input.Category);
        Rules.Require(input.Frequency is Frequency.Once or Frequency.Monthly or Frequency.Semimonthly or Frequency.Weekly or Frequency.Biweekly,
            "INVALID_FREQUENCY", "Choose a supported frequency.");
        var created = await CreateExpense(new(input.Name, input.AmountMinor, input.FirstOn, input.Frequency, true, category, input.IsVariable), ct, isBill: true);
        return created;
    }
    public async Task<MutationResult> ChangeBill(Guid id, ChangeFutureBill input, CancellationToken ct)
    {
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(item.IsBill, "INVALID_BILL", "Choose an active bill.", 409);
        return await ChangeExpense(id, new(input.AmountMinor, true, BillCategory(input.Category), input.IsVariable), ct);
    }
    public async Task<MutationResult> CancelBill(Guid id, CancellationToken ct)
    {
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(item.IsBill, "INVALID_BILL", "Choose an active bill.", 409);
        return await CancelExpense(id, ct);
    }
    public async Task<IReadOnlyList<BillSummary>> Bills(CancellationToken ct)
    {
        var today = Today;
        var bills = await store.List<Obligation>(o => o.IsBill, ct);
        return bills.GroupBy(o => o.SeriesId).Select(g =>
        {
            var series = g.OrderBy(o => o.DueOn).ToList();
            var live = series.Where(o => !o.IsCancelled).ToList();
            var next = live.FirstOrDefault(o => o.RemainingMinor > 0);
            var lastPaid = live.LastOrDefault(o => o.PaidMinor > 0 && o.RemainingMinor == 0);
            var shown = next ?? live.LastOrDefault() ?? series[^1];
            return new BillSummary(shown.Id, g.Key, shown.Name, shown.Category, shown.AmountMinor, shown.IsVariable,
                Recurrence.Infer(series[0].DueOn, series.Select(o => o.DueOn).ToList()),
                live.Any(o => o.DueOn >= today && o.RemainingMinor > 0), next?.Id, next?.DueOn, next?.RemainingMinor ?? 0,
                lastPaid?.Id, lastPaid?.DueOn, live.Count(o => o.RemainingMinor > 0 && o.DueOn < today));
        }).OrderBy(b => b.NextDueOn ?? DateOnly.MaxValue).ThenBy(b => b.Name).ToList();
    }
    private static string BillCategory(string category)
    {
        var match = BillCategories.All.FirstOrDefault(c => string.Equals(c, category?.Trim(), StringComparison.OrdinalIgnoreCase));
        Rules.Require(match is not null, "INVALID_CATEGORY", "Choose a bill category: " + string.Join(", ", BillCategories.All) + ".");
        return match!;
    }
    public async Task<MutationResult> ChangeExpense(Guid id, ChangeFutureExpense input, CancellationToken ct)
    {
        await Wallet(ct); Rules.Money(input.AmountMinor, true);
        var category = Rules.Name(input.Category);
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(item.DebtId is null && !item.IsCancelled, "INVALID_EXPENSE", "Choose an active expense.", 409);
        var series = await store.List<Obligation>(o => o.SeriesId == item.SeriesId && o.DueOn >= item.DueOn, ct);
        foreach (var future in series.Where(o => o.DueOn >= Today && o.PaidMinor == 0 && !o.IsCancelled))
        {
            Rules.Require(input.AmountMinor >= future.ReservedMinor, "PROTECTED_AMOUNT", "New estimate must cover reservations.", 409);
            future.AmountMinor = input.AmountMinor;
            future.Kind = input.Essential ? ObligationKind.EssentialExpense : ObligationKind.OtherExpense;
            future.Category = category; future.IsVariable = input.IsVariable;
        }
        Audit("ExpenseFutureChanged", item.SeriesId); return new(item.SeriesId);
    }
    public async Task<MutationResult> CancelExpense(Guid id, CancellationToken ct)
    {
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(item.DebtId is null && !item.IsCancelled, "INVALID_EXPENSE", "Choose an active expense.", 409);
        var series = await store.List<Obligation>(o => o.SeriesId == item.SeriesId && o.DueOn >= item.DueOn, ct);
        var future = series.Where(o => o.DueOn >= Today && o.PaidMinor == 0 && !o.IsCancelled).ToList();
        Rules.Require(future.All(o => o.ReservedMinor == 0), "PROTECTED_EXPENSE", "Release reservations before cancelling.", 409);
        foreach (var occurrence in future) occurrence.IsCancelled = true;
        Audit("ExpenseFutureCancelled", item.SeriesId); return new(item.SeriesId);
    }
    public async Task<MutationResult> CreateDebt(CreateDebt input, CancellationToken ct)
    {
        await Wallet(ct); var name = Rules.Name(input.Name); Rules.Money(input.BalanceMinor, true); Rules.Money(input.MinimumMinor, true); FutureDate(input.DueOn);
        var type = Rules.Name(input.Type);
        Rules.Require(input.MinimumMinor <= input.BalanceMinor && (input.AnnualRateBps is null || input.AnnualRateBps is >= 0 and <= 100_000),
            "INVALID_DEBT", "Check the balance, minimum payment, and annual interest rate.");
        var debt = new Debt { UserId = user.Id, Name = name, Type = type, BalanceMinor = input.BalanceMinor, MinimumMinor = input.MinimumMinor, AnnualRateBps = input.AnnualRateBps,
            NextDueOn = input.DueOn, Frequency = input.Frequency };
        ApplyEndOfTerm(debt, input.DueOn, input.EndsOn, input.EndFeeMinor, input.EndFeeLabel, input.EndFeeReplacesLast);
        store.Add(debt);
        var seriesId = Guid.NewGuid();
        foreach (var date in RegularDueDates(debt, input.DueOn, Today.AddDays(366)))
            store.Add(new Obligation { UserId = user.Id, SeriesId = seriesId, DebtId = debt.Id, Name = name, Kind = ObligationKind.DebtMinimum, AmountMinor = input.MinimumMinor, DueOn = date });
        AddEndFee(debt);
        Audit("DebtCreated", debt.Id); return new(debt.Id);
    }
    public async Task<MutationResult> ChangeDebt(Guid id, ChangeFutureDebt input, CancellationToken ct)
    {
        await Wallet(ct); Rules.Money(input.MinimumMinor, true); FutureDate(input.DueOn);
        var type = Rules.Name(input.Type);
        Rules.Require(input.AnnualRateBps is null || input.AnnualRateBps is >= 0 and <= 100_000,
            "INVALID_DEBT", "Check the annual interest rate.");
        var debt = await store.Find<Debt>(id, ct) ?? throw Missing();
        Rules.Require(input.MinimumMinor <= debt.BalanceMinor, "INVALID_DEBT", "Minimum payment exceeds the recorded balance.");
        // Card purchase dues belong to their purchases, not to the debt's minimum schedule.
        var old = await store.List<Obligation>(o => o.DebtId == id && o.DueOn >= Today && !o.IsCancelled && o.Category != CardDueCategory, ct);
        Rules.Require(old.All(o => o.ReservedMinor == 0), "PROTECTED_DEBT", "Release future debt reservations before rescheduling.", 409);
        var historical = await store.List<Obligation>(o => o.DebtId == id && o.Category != CardDueCategory, ct);
        ApplyEndOfTerm(debt, input.DueOn, input.EndsOn, input.EndFeeMinor, input.EndFeeLabel, input.EndFeeReplacesLast);
        foreach (var item in old.Where(o => o.PaidMinor == 0)) item.IsCancelled = true;
        debt.MinimumMinor = input.MinimumMinor; debt.AnnualRateBps = input.AnnualRateBps; debt.Type = type;
        debt.NextDueOn = input.DueOn; debt.Frequency = input.Frequency;
        var seriesId = Guid.NewGuid();
        var regular = historical.Where(o => o.Category != EndFeeCategory).ToList();
        foreach (var date in RegularDueDates(debt, input.DueOn, Today.AddDays(366)).Where(d => !regular.Any(o => o.DueOn == d && o.PaidMinor > 0)))
            store.Add(new Obligation { UserId = user.Id, SeriesId = seriesId, DebtId = id, Name = debt.Name, Kind = ObligationKind.DebtMinimum, AmountMinor = input.MinimumMinor, DueOn = date });
        // A fee that is already (part) paid stays as it is; otherwise the new terms replace it.
        if (!historical.Any(o => o.Category == EndFeeCategory && !o.IsCancelled && o.PaidMinor > 0)) AddEndFee(debt);
        Audit("DebtFutureChanged", id); return new(id);
    }
    public async Task<MutationResult> CorrectDebtBalance(Guid id, CorrectDebtBalance input, CancellationToken ct)
    {
        Rules.Money(input.NewBalanceMinor);
        var reason = Rules.Name(input.Reason);
        var debt = await store.Find<Debt>(id, ct) ?? throw Missing();
        Rules.Require(debt.BalanceMinor != input.NewBalanceMinor, "NO_CHANGE", "Enter a changed creditor balance.");
        var correction = new DebtBalanceCorrection { UserId = user.Id, DebtId = id,
            PreviousBalanceMinor = debt.BalanceMinor, NewBalanceMinor = input.NewBalanceMinor,
            Reason = reason, ConfirmedAt = clock.GetUtcNow() };
        debt.BalanceMinor = input.NewBalanceMinor;
        store.Add(correction); Audit("DebtBalanceCorrected", correction.Id); return new(correction.Id);
    }
    public async Task<MutationResult> ConfirmIncome(Guid id, ReceiveIncome input, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        var income = await store.Find<IncomeEvent>(id, ct) ?? throw Missing();
        Rules.Require(income.ConfirmedAt is null, "ALREADY_CONFIRMED", "This income is already confirmed.", 409);
        Rules.Require(income.CancelledAt is null, "INCOME_CANCELLED", "Cancelled income cannot be received.", 409);
        var actual = Rules.Money(input.ActualAmountMinor ?? income.AmountMinor, true);
        var receivedOn = input.ReceivedOn ?? Today;
        Rules.Require(receivedOn <= Today && receivedOn >= income.ExpectedOn.AddDays(-366), "INVALID_DATE", "Choose a valid actual receipt date.");
        wallet.AvailableMinor = Rules.Ledger(checked(wallet.AvailableMinor + actual));
        income.ActualAmountMinor = actual; income.ReceivedOn = receivedOn; income.ConfirmedAt = clock.GetUtcNow();
        Audit("IncomeConfirmed", id); return new(id);
    }
    public async Task<MutationResult> EditIncomeSource(Guid sourceId, EditIncomeSource input, CancellationToken ct)
    {
        var events = await store.List<IncomeEvent>(i => i.SourceId == sourceId, ct);
        Rules.Require(events.Count > 0, "NOT_FOUND", "Income source not found.", 404);
        var future = events.Where(i => i.ConfirmedAt is null && i.CancelledAt is null && i.ExpectedOn >= Today).ToList();
        Rules.Require(future.Count > 0, "NO_FUTURE_EVENTS", "This source has no future expected events to edit.", 409);
        var name = Rules.Name(input.Name); Rules.Money(input.AmountMinor, true);
        foreach (var item in future) { item.Name = name; item.AmountMinor = input.AmountMinor; item.SourceActive = input.Active; item.IsPayday = input.IsPayday ?? item.IsPayday; }
        if (!input.Active) foreach (var item in future) item.CancelledAt = clock.GetUtcNow();
        Audit(input.Active ? "IncomeSourceEdited" : "IncomeSourceCancelled", sourceId); return new(sourceId);
    }
    public async Task<MutationResult> EditIncomeEvent(Guid id, EditIncomeEvent input, CancellationToken ct)
    {
        var item = await store.Find<IncomeEvent>(id, ct) ?? throw Missing();
        Rules.Require(item.ConfirmedAt is null && item.CancelledAt is null && item.ExpectedOn >= Today, "IMMUTABLE_INCOME", "Only future, unconfirmed income can be edited.", 409);
        Rules.Money(input.AmountMinor, true); FutureDate(input.ExpectedOn);
        var duplicate = await store.List<IncomeEvent>(i => i.SourceId == item.SourceId && i.ExpectedOn == input.ExpectedOn && i.Id != id, ct);
        Rules.Require(duplicate.Count == 0, "DUPLICATE_INCOME_DATE", "This source already has an event on that date.", 409);
        item.AmountMinor = input.AmountMinor; item.ExpectedOn = input.ExpectedOn; Audit("IncomeEventEdited", id); return new(id);
    }
    public async Task<MutationResult> CancelIncomeEvent(Guid id, CancellationToken ct)
    {
        var item = await store.Find<IncomeEvent>(id, ct) ?? throw Missing();
        Rules.Require(item.ConfirmedAt is null && item.CancelledAt is null && item.ExpectedOn >= Today, "IMMUTABLE_INCOME", "Only future, unconfirmed income can be cancelled.", 409);
        item.CancelledAt = clock.GetUtcNow(); Audit("IncomeEventCancelled", id); return new(id);
    }
    public async Task<MutationResult> ExtendIncomeSource(Guid sourceId, CancellationToken ct)
    {
        var events = await store.List<IncomeEvent>(i => i.SourceId == sourceId, ct);
        Rules.Require(events.Count > 0, "NOT_FOUND", "Income source not found.", 404);
        var source = events[0];
        var frequency = source.Frequency == Frequency.Once
            ? Recurrence.Infer(source.AnchorOn, events.Select(i => i.ExpectedOn).ToList())
            : source.Frequency;
        Rules.Require(source.SourceActive && frequency != Frequency.Once, "SOURCE_INACTIVE", "This source is inactive or irregular and cannot be extended.", 409);
        foreach (var item in events) { item.AnchorOn = source.AnchorOn; item.Frequency = frequency; }
        var horizon = Today.AddDays(366); var existing = events.Select(i => i.ExpectedOn).ToHashSet();
        foreach (var date in Recurrence.Expand(source.AnchorOn, frequency, horizon).Where(d => d > events.Max(i => i.ExpectedOn) && !existing.Contains(d)))
            store.Add(new IncomeEvent { UserId = user.Id, SourceId = sourceId, Name = source.Name, AmountMinor = source.AmountMinor, ExpectedOn = date, AnchorOn = source.AnchorOn, Frequency = frequency,
                IsPayday = events.MaxBy(i => i.ExpectedOn)!.IsPayday });
        Audit("IncomeHorizonExtended", sourceId); return new(sourceId);
    }
    public async Task<MutationResult> Pay(Guid id, ConfirmPayment input, CancellationToken ct)
    {
        var wallet = await Wallet(ct); Rules.Money(input.AmountMinor, true);
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(!item.IsCancelled, "CANCELLED", "This expense was cancelled.", 409);
        var overPlan = input.AmountMinor > item.RemainingMinor;
        Rules.Require(!overPlan || item.DebtId is null && input.ReportedActual, "OVERPAYMENT", "Actual expense above the estimate must be marked as reported spending.", 409);
        Rules.Require(input.ReportedActual || input.AmountMinor <= wallet.AvailableMinor, "INSUFFICIENT_CASH", "Payment exceeds your confirmed available money.", 409);
        Rules.Require(!input.ReportedActual || item.DebtId is null, "INVALID_ACTUAL", "Reported actual spending applies to expenses only.");
        var actualOn = input.ActualOn ?? Today;
        Rules.Require(actualOn <= Today, "INVALID_DATE", "Actual payment date cannot be in the future.");
        var reason = input.Reason?.Trim() ?? "";
        Rules.Require(!input.ReportedActual || reason.Length is >= 1 and <= 200, "REASON_REQUIRED", "Explain the reported actual expense in 200 characters or fewer.");
        var reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim();
        Rules.Require(reference is null || reference.Length <= 100, "INVALID_REFERENCE", "Enter a reference number of 100 characters or fewer.");
        if (input.ReportedActual)
        {
            item.OriginalEstimateMinor ??= item.AmountMinor;
            item.AmountMinor = Rules.Money(checked(item.PaidMinor + input.AmountMinor), true);
        }
        if (item.DebtId is { } debtId)
        {
            var debt = await store.Find<Debt>(debtId, ct) ?? throw Missing();
            Rules.Require(input.AllocationUnknown || input.PrincipalMinor is not null, "ALLOCATION_REQUIRED", "Enter the creditor's principal, interest and fees, or mark the allocation unknown.");
            Rules.Require(!input.AllocationUnknown || input.PrincipalMinor is null && input.InterestMinor is null && input.FeesMinor is null,
                "INVALID_ALLOCATION", "Unknown allocation cannot include inferred amounts.");
            if (!input.AllocationUnknown)
            {
                Rules.Money(input.PrincipalMinor!.Value); Rules.Money(input.InterestMinor ?? 0); Rules.Money(input.FeesMinor ?? 0);
                Rules.Require(checked(input.PrincipalMinor.Value + (input.InterestMinor ?? 0) + (input.FeesMinor ?? 0)) == input.AmountMinor,
                    "INVALID_ALLOCATION", "Principal, interest and fees must equal the payment.");
                Rules.Require(input.PrincipalMinor.Value <= debt.BalanceMinor, "OVERPAYMENT", "Principal exceeds the recorded debt balance.", 409);
                debt.BalanceMinor -= input.PrincipalMinor.Value;
            }
        }
        else Rules.Require(input.PrincipalMinor is null && input.InterestMinor is null && input.FeesMinor is null && !input.AllocationUnknown,
            "INVALID_ALLOCATION", "Expense payments do not have debt allocation.");
        wallet.AvailableMinor = Rules.Ledger(checked(wallet.AvailableMinor - input.AmountMinor)); item.PaidMinor += input.AmountMinor;
        var reservedBeforePayment = item.ReservedMinor;
        item.ReservedMinor = input.ReportedActual ? 0 : Math.Max(0, item.ReservedMinor - input.AmountMinor);
        if (reservedBeforePayment > 0)
            store.Add(new AuditEvent { UserId = user.Id, Action = "ReservationConsumed", EntityId = id,
                CreatedAt = clock.GetUtcNow(), DataJson = JsonSerializer.Serialize(new {
                    paymentMinor = input.AmountMinor, consumedMinor = Math.Min(reservedBeforePayment, input.AmountMinor),
                    releasedMinor = reservedBeforePayment - Math.Min(reservedBeforePayment, input.AmountMinor) - item.ReservedMinor,
                    activeMinor = item.ReservedMinor }) });
        var payment = new Payment { UserId = user.Id, ObligationId = id, AmountMinor = input.AmountMinor,
            PrincipalMinor = input.PrincipalMinor, InterestMinor = input.InterestMinor, FeesMinor = input.FeesMinor,
            AllocationUnknown = input.AllocationUnknown, ActualOn = actualOn, Reason = reason, Reference = reference, ConfirmedAt = clock.GetUtcNow() };
        store.Add(payment); Audit("PaymentConfirmed", payment.Id); return new(payment.Id);
    }
    public async Task<MutationResult> Reverse(Guid id, ReversePayment input, CancellationToken ct)
    {
        var payment = await store.Find<Payment>(id, ct) ?? throw Missing();
        Rules.Require(!(await store.List<PaymentCorrection>(x => x.OriginalPaymentId == id, ct)).Any(),
            "ALREADY_REVERSED", "This payment already has a reversal.", 409);
        return await Correct(id, new(CorrectionKind.Reversal, payment.AmountMinor, payment.PrincipalMinor, input.Reason), ct);
    }
    public async Task<MutationResult> Correct(Guid id, CorrectPayment input, CancellationToken ct)
    {
        var reason = Rules.Name(input.Reason); Rules.Money(input.AmountMinor, true);
        Rules.Require(Enum.IsDefined(input.Kind), "INVALID_CORRECTION", "Choose reversal, refund, or adjustment.");
        var payment = await store.Find<Payment>(id, ct) ?? throw Missing();
        var previous = await store.List<PaymentCorrection>(x => x.OriginalPaymentId == id, ct);
        Rules.Require(input.AmountMinor <= payment.AmountMinor - previous.Sum(x => x.AmountMinor), "EXCESS_CORRECTION",
            "Corrections cannot exceed the original payment.", 409);
        Rules.Require(input.Kind != CorrectionKind.Reversal || previous.Count == 0 && input.AmountMinor == payment.AmountMinor,
            "INVALID_REVERSAL", "A reversal must cover the untouched full payment.", 409);
        if (payment.PrincipalMinor is { } principal)
        {
            Rules.Require(input.PrincipalMinor is >= 0 && input.PrincipalMinor <= principal - previous.Sum(x => x.PrincipalMinor ?? 0)
                && input.PrincipalMinor <= input.AmountMinor, "INVALID_ALLOCATION", "Enter the principal portion being restored.");
        }
        else Rules.Require(input.PrincipalMinor is null, "INVALID_ALLOCATION", "Unknown principal cannot be inferred.");
        var item = await store.Find<Obligation>(payment.ObligationId, ct) ?? throw Missing();
        var wallet = await Wallet(ct);
        wallet.AvailableMinor = Rules.Ledger(checked(wallet.AvailableMinor + input.AmountMinor));
        item.PaidMinor -= input.AmountMinor;
        // An additional debt payment's obligation exists only to record that payment. Undoing
        // money on it must not leave a new bill behind: shrink it to what is still paid, or
        // cancel it when nothing is left.
        if (item.Kind == ObligationKind.DebtAdditional)
        {
            if (item.PaidMinor > 0) item.AmountMinor = item.PaidMinor;
            else { item.IsCancelled = true; item.ReservedMinor = 0; }
        }
        if (item.OriginalEstimateMinor is { } estimate)
            item.AmountMinor = item.PaidMinor > 0 ? item.PaidMinor : estimate;
        if (item.DebtId is { } debtId && input.PrincipalMinor is { } restoredPrincipal)
        {
            var debt = await store.Find<Debt>(debtId, ct) ?? throw Missing();
            debt.BalanceMinor = Rules.Money(checked(debt.BalanceMinor + restoredPrincipal));
        }
        var correction = new PaymentCorrection { UserId = user.Id, OriginalPaymentId = id, Kind = input.Kind, AmountMinor = input.AmountMinor,
            PrincipalMinor = input.PrincipalMinor, Reason = reason, ConfirmedAt = clock.GetUtcNow() };
        store.Add(correction); Audit("PaymentCorrected", correction.Id); return new(correction.Id);
    }
    public async Task<MutationResult> PayExtraDebt(Guid id, ConfirmExtraDebtPayment input, CancellationToken ct)
    {
        var debt = await store.Find<Debt>(id, ct) ?? throw Missing();
        Rules.Money(input.AmountMinor, true);
        Rules.Require(input.AmountMinor <= debt.BalanceMinor, "OVERPAYMENT", "Extra repayment exceeds the recorded debt balance.", 409);
        var forecast = await Forecast(Today.AddDays(90), ct);
        var safe = forecast.Shortages.Count == 0 ? forecast.SafeToSpendMinor : 0;
        Rules.Require(input.AmountMinor <= safe, "PROTECTED_CASH", "Extra repayment exceeds money available after planned commitments.", 409);
        var item = new Obligation { UserId = user.Id, SeriesId = Guid.NewGuid(), DebtId = id, Name = debt.Name,
            Kind = ObligationKind.DebtAdditional, AmountMinor = input.AmountMinor, DueOn = Today };
        store.Add(item);
        return await Pay(item.Id, new(input.AmountMinor, input.PrincipalMinor, input.InterestMinor, input.FeesMinor, input.AllocationUnknown, ActualOn: input.ActualOn), ct);
    }
    public async Task<object> ExtraDebtGuidance(Guid id, CancellationToken ct)
    {
        var debt = await store.Find<Debt>(id, ct) ?? throw Missing();
        var forecast = await Forecast(Today.AddDays(90), ct);
        return new { suggestedExtraRepaymentMinor = forecast.Shortages.Count == 0 ? Math.Min(forecast.SafeToSpendMinor, debt.BalanceMinor) : 0,
            horizonEnd = forecast.HorizonEnd,
            reason = forecast.Shortages.Count == 0 ? "After protected commitments in the next 90 days." : "Upcoming commitments have a shortage." };
    }
    // BG-36: read-only snowball/avalanche guidance. Protection uses the same 90-day
    // forecast as extra-payment guidance, so suggestions never take protected funds.
    public async Task<DebtStrategyResult> DebtStrategy(DebtStrategyKind strategy, long? monthlyExtraMinor, CancellationToken ct)
    {
        var forecast = await Forecast(Today.AddDays(90), ct);
        var debts = (await store.List<Debt>(d => d.BalanceMinor > 0, ct))
            .Select(d => new DebtTerms(d.Id, d.Name, d.BalanceMinor, d.MinimumMinor, d.AnnualRateBps, d.Frequency, d.EndsOn)).ToList();
        return Domain.Planning.DebtStrategy.Plan(debts, strategy, monthlyExtraMinor ?? 0,
            new(forecast.SafeToSpendMinor, forecast.Shortages.Count, forecast.HorizonEnd), Today);
    }
    public async Task<MutationResult> Reserve(Guid id, SetReservation input, CancellationToken ct)
    {
        var wallet = await Wallet(ct); Rules.Money(input.AmountMinor);
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(!item.IsCancelled, "CANCELLED", "This expense was cancelled.", 409);
        if (item.DebtId is { } debtId && input.AmountMinor > 0)
        {
            var debt = await store.Find<Debt>(debtId, ct) ?? throw Missing();
            Rules.Require(debt.BalanceMinor > 0, "SETTLED_DEBT", "This debt has no recorded balance to reserve.", 409);
        }
        Rules.Require(input.AmountMinor <= item.RemainingMinor, "EXCESS_RESERVATION", "Reservation exceeds the unpaid amount.", 409);
        var totalOthers = (await store.List<Obligation>(o => o.Id != id, ct)).Sum(o => o.ReservedMinor);
        Rules.Require(checked(totalOthers + input.AmountMinor) <= wallet.AvailableMinor, "INSUFFICIENT_CASH", "Reservations exceed confirmed cash.", 409);
        var previous = item.ReservedMinor;
        Rules.Require(previous != input.AmountMinor, "NO_CHANGE", "Choose a changed reservation amount.");
        item.ReservedMinor = input.AmountMinor;
        store.Add(new AuditEvent { UserId = user.Id, Action = input.AmountMinor == 0 ? "ReservationReleased" : "ReservationSet",
            EntityId = id, CreatedAt = clock.GetUtcNow(),
            DataJson = JsonSerializer.Serialize(new { previousMinor = previous, activeMinor = input.AmountMinor }) });
        return new(id);
    }
    public async Task<ForecastResult> Forecast(DateOnly end, CancellationToken ct) =>
        Domain.Planning.Forecast.Calculate(await BuildForecastInput(end, ct)) with { CalculatedAt = clock.GetUtcNow() };
    /// <summary>
    /// The live plan for a read-only request: the same calculation as <see cref="Forecast"/>, but its records
    /// come from one database round trip (one consistent snapshot) instead of one query per record type.
    /// Only for requests that change nothing: it does not see this request's unsaved changes.
    /// </summary>
    public async Task<ForecastResult> ForecastReadOnly(DateOnly end, CancellationToken ct) =>
        Domain.Planning.Forecast.Calculate(await BuildForecastInput(end, ct, await Snapshot(end, ct))) with { CalculatedAt = clock.GetUtcNow() };
    // Looks back a year: the By payday view finds the payday that started the current interval.
    private Task<PlanSnapshot> Snapshot(DateOnly end, CancellationToken ct) => store.PlanSnapshot(Today.AddDays(-366), end, ct);
    // Tracked reads by default; with a snapshot, the same filters run in memory over its rows.
    private async Task<List<T>> Read<T>(PlanSnapshot? snapshot, System.Linq.Expressions.Expression<Func<T, bool>>? predicate, CancellationToken ct) where T : OwnedRecord
    {
        if (snapshot is null) return await store.List(predicate, ct);
        var rows = predicate is null ? snapshot.Rows<T>() : snapshot.Rows<T>().Where(predicate.Compile()).ToList();
        Rules.Require(rows.Count <= 5000, "RECORD_LIMIT", "This preview supports up to 5,000 records per query.", 409);
        return rows;
    }
    // BG-55: read-only payday interval view over the same inputs as the live forecast.
    public async Task<PaydayPlanResult> PaydayPlan(DateOnly end, CancellationToken ct, bool readOnly = false)
    {
        Rules.Require(end >= Today && end <= Today.AddDays(90), "INVALID_HORIZON", "Choose a forecast horizon of up to 90 days.");
        var snapshot = readOnly ? await Snapshot(end, ct) : null;
        var input = await BuildForecastInput(end, ct, snapshot);
        var forecast = Domain.Planning.Forecast.Calculate(input);
        // Look back far enough to find the payday that started the current interval.
        var lookback = Today.AddDays(-366);
        var income = await Read<IncomeEvent>(snapshot, i => i.CancelledAt == null && i.ExpectedOn >= lookback && i.ExpectedOn <= end, ct);
        var currentStart = Domain.Planning.PaydayPlan.IntervalStart(Today, income.Where(i => i.IsPayday).Select(i => i.ExpectedOn).ToList()) ?? Today;
        income = income.Where(i => i.ExpectedOn >= currentStart).ToList();
        var unpaid = input.Obligations.Select(o => o.Id).ToHashSet();
        var paid = await Read<Obligation>(snapshot, o => !o.IsCancelled && o.PaidMinor > 0 && o.DueOn >= currentStart && o.DueOn <= end, ct);
        // Paid or part-paid items the forecast left out have nothing left to protect (settled or
        // capped card dues), so show them as settled rather than with a remainder nobody funds.
        var obligations = input.Obligations.Where(o => o.DueOn <= end)
            .Concat(paid.Where(o => !unpaid.Contains(o.Id)).Select(o => o.RemainingMinor > 0 ? Capped(o, o.PaidMinor) : o)).ToList();
        var debtTypes = (await Read<Debt>(snapshot, null, ct)).ToDictionary(d => d.Id, d => d.Type);
        return Domain.Planning.PaydayPlan.Build(Today, end, input.AvailableMinor, income, obligations, forecast.Funding ?? [], debtTypes)
            with { CalculatedAt = clock.GetUtcNow() };
    }
    // BG-37: read-only what-if. Uses the same inputs as the live forecast and saves nothing.
    public async Task<AffordabilityResult> Affordability(long purchaseMinor, DateOnly? purchaseOn, DateOnly? horizonEnd, CancellationToken ct)
    {
        var on = purchaseOn ?? Today;
        var end = horizonEnd ?? Today.AddDays(30);
        Rules.Require(end >= Today && end <= Today.AddDays(90), "INVALID_HORIZON", "Choose a forecast horizon of up to 90 days.");
        return Domain.Planning.Affordability.Simulate(await BuildForecastInput(end, ct), purchaseMinor, on);
    }
    internal static List<Obligation> CapToBalance(IReadOnlyList<Obligation> obligations, IReadOnlyDictionary<Guid, long> balances)
    {
        var left = new Dictionary<Guid, long>(balances);
        var result = new List<Obligation>(obligations.Count);
        foreach (var o in obligations.OrderBy(o => o.DueOn).ThenBy(o => o.Id))
        {
            if (o.DebtId is not { } debtId || !left.TryGetValue(debtId, out var budget)) { result.Add(o); continue; }
            var protect = Math.Min(o.RemainingMinor, budget);
            left[debtId] = budget - protect;
            if (protect == o.RemainingMinor) { result.Add(o); continue; }
            if (protect == 0) continue;
            result.Add(Capped(o, o.PaidMinor + protect));
        }
        var kept = result.ToDictionary(r => r.Id);
        return obligations.Where(o => kept.ContainsKey(o.Id)).Select(o => kept[o.Id]).ToList();
    }
    // A read-only copy for planning; the stored obligation is never changed.
    internal static Obligation Capped(Obligation o, long amountMinor) => new()
    {
        Id = o.Id, UserId = o.UserId, SeriesId = o.SeriesId, Name = o.Name, Kind = o.Kind, AmountMinor = amountMinor,
        OriginalEstimateMinor = o.OriginalEstimateMinor, PaidMinor = o.PaidMinor,
        ReservedMinor = Math.Min(o.ReservedMinor, amountMinor - o.PaidMinor), DueOn = o.DueOn, DebtId = o.DebtId,
        Category = o.Category, IsVariable = o.IsVariable, IsBill = o.IsBill, IsCancelled = o.IsCancelled
    };
    // ---- BG-65 planned early or bulk payments ----
    private async Task<List<DateOnly>> Paydays(CancellationToken ct, PlanSnapshot? snapshot = null)
    {
        var from = Today.AddDays(-366);
        return (await Read<IncomeEvent>(snapshot, i => i.IsPayday && i.CancelledAt == null && i.ExpectedOn >= from, ct))
            .Select(i => i.ExpectedOn).Distinct().Order().ToList();
    }
    // Filtered in memory: a plan completed or cancelled in this request is no longer active.
    private async Task<List<PlannedPayment>> ActivePlans(CancellationToken ct, PlanSnapshot? snapshot = null) =>
        (await Read<PlannedPayment>(snapshot, null, ct)).Where(p => p.Status == PlannedPaymentStatus.Active).ToList();
    public async Task<IReadOnlyList<PlannedPaymentView>> PlannedPayments(CancellationToken ct)
    {
        var plans = await store.List<PlannedPayment>(ct: ct);
        var paydays = await Paydays(ct);
        var debts = (await store.List<Debt>(ct: ct)).ToDictionary(d => d.Id);
        var targetIds = plans.Where(p => p.ObligationId != null).Select(p => p.ObligationId!.Value).ToHashSet();
        var bills = (await store.List<Obligation>(o => targetIds.Contains(o.Id), ct)).ToDictionary(o => o.Id);
        return plans.OrderBy(p => p.Status).ThenBy(p => p.TargetOn).ThenBy(p => p.Name).Select(p =>
        {
            var schedule = Domain.Planning.PlannedPayments.Schedule(p, paydays, Today);
            var debt = p.DebtId is { } d && debts.TryGetValue(d, out var x) ? x : null;
            long? saved = null;
            if (debt is not null && p.Status != PlannedPaymentStatus.Cancelled)
            {
                var months = Math.Max(1, (p.TargetOn.Year - Today.Year) * 12 + p.TargetOn.Month - Today.Month);
                saved = Domain.Planning.PlannedPayments.InterestSaved(debt.BalanceMinor, debt.AnnualRateBps,
                    Domain.Planning.DebtStrategy.MonthlyMinimum(new(debt.Id, debt.Name, debt.BalanceMinor, debt.MinimumMinor, debt.AnnualRateBps, debt.Frequency)),
                    Math.Min(p.TargetMinor, debt.BalanceMinor), months);
            }
            var active = p.Status == PlannedPaymentStatus.Active;
            return new PlannedPaymentView(p.Id, p.Name, p.DebtId is null ? "Bill" : "Debt", p.DebtId, p.ObligationId,
                debt?.Name ?? (p.ObligationId is { } o && bills.TryGetValue(o, out var bill) ? bill.Name : null),
                p.TargetMinor, p.TargetOn, p.StartOn, p.Mode, p.FixedMinor, p.Status,
                active ? schedule.AccumulatedMinor : 0, active ? schedule.RemainingMinor : 0, schedule.FixedFallsShort,
                active ? schedule.Slots : [], saved, p.PaymentId, p.CreatedAt, p.ClosedAt);
        }).ToList();
    }
    private async Task ValidatePlan(PlannedPayment plan, SavePlannedPayment input, CancellationToken ct)
    {
        Rules.Money(input.TargetMinor, true);
        Rules.Require(input.TargetOn >= Today && input.TargetOn <= Today.AddDays(366), "INVALID_DATE", "Choose a target date from today through the next year.");
        Rules.Require(Enum.IsDefined(input.Mode), "INVALID_MODE", "Choose an even split or a fixed amount per payday.");
        Rules.Require(input.Mode == SetAsideMode.Even ? input.FixedMinor is null : input.FixedMinor is > 0 && input.FixedMinor <= input.TargetMinor,
            "INVALID_SET_ASIDE", "Enter a fixed amount per payday that is no more than the target.");
        Rules.Require(input.DebtId is null != input.ObligationId is null, "INVALID_TARGET", "Choose one debt, loan, card or bill to pay.");
        string targetName;
        if (input.DebtId is { } debtId)
        {
            var debt = await store.Find<Debt>(debtId, ct) ?? throw Missing();
            Rules.Require(debt.BalanceMinor > 0, "SETTLED_DEBT", "This debt has no recorded balance to pay.", 409);
            Rules.Require(input.TargetMinor <= debt.BalanceMinor, "OVERPAYMENT", "The planned payment exceeds the recorded balance.", 409);
            targetName = debt.Name;
        }
        else
        {
            var bill = await store.Find<Obligation>(input.ObligationId!.Value, ct) ?? throw Missing();
            Rules.Require(bill.DebtId is null && !bill.IsCancelled && bill.RemainingMinor > 0 && bill.Kind != ObligationKind.SetAside,
                "INVALID_TARGET", "Choose an unpaid bill.", 409);
            Rules.Require(input.TargetMinor <= bill.RemainingMinor, "OVERPAYMENT", "The planned payment exceeds what is left on the bill.", 409);
            Rules.Require(input.TargetOn <= bill.DueOn, "INVALID_DATE", "Plan to pay the bill on or before its due date.");
            var others = (await ActivePlans(ct)).Where(p => p.Id != plan.Id && p.ObligationId == bill.Id);
            Rules.Require(!others.Any(), "PLAN_EXISTS", "This bill already has a planned payment.", 409);
            targetName = bill.Name;
        }
        plan.Name = string.IsNullOrWhiteSpace(input.Name) ? $"Pay {targetName}" : Rules.Name(input.Name);
        plan.DebtId = input.DebtId; plan.ObligationId = input.ObligationId;
        plan.TargetMinor = input.TargetMinor; plan.TargetOn = input.TargetOn;
        plan.Mode = input.Mode; plan.FixedMinor = input.FixedMinor;
    }
    public async Task<MutationResult> CreatePlannedPayment(SavePlannedPayment input, CancellationToken ct)
    {
        await Wallet(ct);
        var plan = new PlannedPayment { UserId = user.Id, StartOn = Today, Status = PlannedPaymentStatus.Active, CreatedAt = clock.GetUtcNow() };
        await ValidatePlan(plan, input, ct);
        store.Add(plan); Audit("PlannedPaymentCreated", plan.Id); return new(plan.Id);
    }
    public async Task<MutationResult> EditPlannedPayment(Guid id, SavePlannedPayment input, CancellationToken ct)
    {
        var plan = await store.Find<PlannedPayment>(id, ct) ?? throw Missing();
        Rules.Require(plan.Status == PlannedPaymentStatus.Active, "PLAN_CLOSED", "This planned payment is already paid or cancelled.", 409);
        // What was already set aside stays set aside: the new schedule keeps the original start.
        await ValidatePlan(plan, input, ct);
        Audit("PlannedPaymentEdited", id); return new(id);
    }
    public async Task<MutationResult> CancelPlannedPayment(Guid id, CancellationToken ct)
    {
        var plan = await store.Find<PlannedPayment>(id, ct) ?? throw Missing();
        Rules.Require(plan.Status == PlannedPaymentStatus.Active, "PLAN_CLOSED", "This planned payment is already paid or cancelled.", 409);
        plan.Status = PlannedPaymentStatus.Cancelled; plan.ClosedAt = clock.GetUtcNow();
        Audit("PlannedPaymentCancelled", id); return new(id);
    }
    /// <summary>Records the bulk payment as a normal payment and releases the set-aside, so nothing is protected twice.</summary>
    public async Task<MutationResult> CompletePlannedPayment(Guid id, CompletePlannedPayment input, CancellationToken ct)
    {
        var plan = await store.Find<PlannedPayment>(id, ct) ?? throw Missing();
        Rules.Require(plan.Status == PlannedPaymentStatus.Active, "PLAN_CLOSED", "This planned payment is already paid or cancelled.", 409);
        var amount = input.AmountMinor ?? plan.TargetMinor;
        plan.Status = PlannedPaymentStatus.Completed; plan.ClosedAt = clock.GetUtcNow();
        var payment = plan.DebtId is { } debtId
            ? await PayExtraDebt(debtId, new(amount, input.PrincipalMinor, input.InterestMinor, input.FeesMinor, input.AllocationUnknown, input.ActualOn), ct)
            : await Pay(plan.ObligationId!.Value, new(amount, ActualOn: input.ActualOn), ct);
        plan.PaymentId = payment.Id;
        Audit("PlannedPaymentCompleted", id); return new(payment.Id);
    }

    private async Task<ForecastInput> BuildForecastInput(DateOnly end, CancellationToken ct, PlanSnapshot? snapshot = null)
    {
        var wallet = (await Read<Wallet>(snapshot, null, ct)).SingleOrDefault()
            ?? throw new RuleViolation("SETUP_REQUIRED", "Set up your confirmed available money first.", 409);
        var goals = await Read<SavingsGoal>(snapshot, g => g.Status == SavingsGoalStatus.Active, ct);
        var plannedSavings = checked(wallet.PlannedSavingsMinor + goals.Sum(g => g.PlannedMinor));
        Rules.Money(plannedSavings);
        var debts = await Read<Debt>(snapshot, null, ct);
        var openDebtIds = debts.Where(d => d.BalanceMinor > 0).Select(d => d.Id).ToHashSet();
        var obligations = await Read<Obligation>(snapshot, o => !o.IsCancelled && (o.DueOn <= end || o.ReservedMinor > 0) && o.PaidMinor < o.AmountMinor, ct);
        // A zero recorded balance has no remaining minimum to protect. Keep the scheduled
        // records intact so a later statement correction or payment reversal can restore them.
        obligations = obligations.Where(o => o.DebtId is null || openDebtIds.Contains(o.DebtId.Value)).ToList();
        // Card dues are the card's outstanding purchases, so together they can never exceed the
        // card's recorded balance. A payment recorded on the card's debt without picking a due
        // lowers the balance but not the dues; cap them (earliest due first) so it isn't counted twice.
        var cardDebtIds = (await Read<Card>(snapshot, c => c.DebtId != null, ct)).Select(c => c.DebtId!.Value).ToHashSet();
        obligations = CapToBalance(obligations, debts.Where(d => cardDebtIds.Contains(d.Id)).ToDictionary(d => d.Id, d => d.BalanceMinor));
        // BG-65: protect each planned payment through its set-asides. A plan for a debt settles nothing
        // until it is paid, so it is dropped once the debt has no balance. A bill covered by a plan is
        // protected through the plan's set-asides instead of on its due date, so it is never counted twice.
        var plans = (await ActivePlans(ct, snapshot)).Where(p => p.DebtId is null || openDebtIds.Contains(p.DebtId.Value)).ToList();
        var billIds = plans.Where(p => p.ObligationId != null).Select(p => p.ObligationId!.Value).ToList();
        if (billIds.Count > 0)
        {
            // A bill paid or stopped outside the plan needs no more set-aside.
            var open = (await Read<Obligation>(snapshot, o => billIds.Contains(o.Id), ct))
                .Where(o => !o.IsCancelled && o.RemainingMinor > 0).Select(o => o.Id).ToHashSet();
            plans = plans.Where(p => p.ObligationId is null || open.Contains(p.ObligationId.Value)).ToList();
        }
        if (plans.Count > 0)
        {
            var paydays = await Paydays(ct, snapshot);
            var covered = plans.Where(p => p.ObligationId != null).ToDictionary(p => p.ObligationId!.Value, p => p.TargetMinor);
            obligations = obligations.Select(o => covered.TryGetValue(o.Id, out var target)
                    ? o.RemainingMinor - Math.Min(target, o.RemainingMinor) == 0 ? null : Capped(o, o.AmountMinor - Math.Min(target, o.RemainingMinor))
                    : o).OfType<Obligation>().ToList();
            foreach (var plan in plans)
                obligations.AddRange(Domain.Planning.PlannedPayments.AsObligations(plan, Domain.Planning.PlannedPayments.Schedule(plan, paydays, Today))
                    .Where(o => o.DueOn <= end));
        }
        return new(wallet.AvailableMinor, wallet.BufferMinor, plannedSavings, Today, end,
            await Read<IncomeEvent>(snapshot, i => i.ConfirmedAt == null && i.CancelledAt == null && i.ExpectedOn >= Today && i.ExpectedOn <= end, ct),
            obligations);
    }
    // BG-33 scheduled horizon extension. Adds only expected/unpaid future occurrences up to
    // one year ahead; it never confirms income, records payments or touches cash. Safe to
    // rerun: dates already materialized (including cancelled ones) are never recreated.
    public async Task<HorizonExtension> ExtendRecurringHorizon(CancellationToken ct)
    {
        var horizon = Today.AddDays(366);
        int income = 0, expenses = 0, debts = 0;
        foreach (var events in (await store.List<IncomeEvent>(ct: ct)).GroupBy(i => i.SourceId).Select(g => g.ToList()))
        {
            var latest = events.MaxBy(i => i.ExpectedOn)!;
            if (!latest.SourceActive || latest.ExpectedOn >= horizon) continue;
            var frequency = latest.Frequency == Frequency.Once
                ? Recurrence.Infer(latest.AnchorOn, events.Select(i => i.ExpectedOn).ToList()) : latest.Frequency;
            if (frequency == Frequency.Once) continue;
            var added = Next(latest.AnchorOn, frequency, latest.ExpectedOn, horizon, events.Select(i => i.ExpectedOn));
            foreach (var date in added)
                store.Add(new IncomeEvent { UserId = user.Id, SourceId = latest.SourceId, Name = latest.Name, AmountMinor = latest.AmountMinor,
                    ExpectedOn = date, AnchorOn = latest.AnchorOn, Frequency = frequency, IsPayday = latest.IsPayday });
            if (added.Count > 0) { income += added.Count; ScheduledAudit(latest.SourceId, added.Count); }
        }
        var obligations = await store.List<Obligation>(o => o.Kind != ObligationKind.DebtAdditional, ct);
        foreach (var series in obligations.Where(o => o.DebtId is null).GroupBy(o => o.SeriesId).Select(g => g.OrderBy(o => o.DueOn).ToList()))
        {
            // Cancelling an expense cancels all its future occurrences, so a cancelled
            // latest occurrence means the user stopped this series.
            var latest = series[^1];
            if (latest.IsCancelled || latest.DueOn >= horizon) continue;
            var frequency = Recurrence.Infer(series[0].DueOn, series.Select(o => o.DueOn).ToList());
            if (frequency == Frequency.Once) continue;
            var added = Next(series[0].DueOn, frequency, latest.DueOn, horizon, series.Select(o => o.DueOn));
            foreach (var date in added)
                store.Add(new Obligation { UserId = user.Id, SeriesId = latest.SeriesId, Name = latest.Name, Kind = latest.Kind,
                    AmountMinor = latest.OriginalEstimateMinor ?? latest.AmountMinor, DueOn = date, Category = latest.Category, IsVariable = latest.IsVariable,
                    IsBill = latest.IsBill });
            if (added.Count > 0) { expenses += added.Count; ScheduledAudit(latest.SeriesId, added.Count); }
        }
        foreach (var debt in await store.List<Debt>(d => d.Frequency != Frequency.Once && d.BalanceMinor > 0, ct))
        {
            // Card purchase dues belong to purchases, not to the minimum schedule.
            var minimums = obligations.Where(o => o.DebtId == debt.Id && o.Kind == ObligationKind.DebtMinimum && o.Category != CardDueCategory && o.Category != EndFeeCategory).ToList();
            var active = minimums.Where(o => !o.IsCancelled).ToList();
            if (active.Count == 0) continue;
            var latest = active.MaxBy(o => o.DueOn)!;
            var series = active.Where(o => o.SeriesId == latest.SeriesId).OrderBy(o => o.DueOn).ToList();
            // BG-63: the regular schedule stops at the end date.
            var stop = debt.EndsOn is { } ends && ends < horizon ? ends : horizon;
            if (latest.DueOn >= stop) continue;
            var added = Next(series[0].DueOn, debt.Frequency, latest.DueOn, stop, minimums.Select(o => o.DueOn))
                .Where(d => !(debt.EndFeeReplacesLast && debt.EndFeeMinor is not null && d == debt.EndsOn)).ToList();
            foreach (var date in added)
                store.Add(new Obligation { UserId = user.Id, SeriesId = latest.SeriesId, DebtId = debt.Id, Name = debt.Name,
                    Kind = ObligationKind.DebtMinimum, AmountMinor = debt.MinimumMinor, DueOn = date });
            if (added.Count > 0) { debts += added.Count; ScheduledAudit(latest.SeriesId, added.Count); }
        }
        return new(income, expenses, debts);
    }
    private static List<DateOnly> Next(DateOnly anchor, Frequency frequency, DateOnly latest, DateOnly horizon, IEnumerable<DateOnly> existing)
    {
        var known = existing.ToHashSet();
        return Recurrence.Expand(anchor, frequency, horizon).Where(d => d > latest && !known.Contains(d)).ToList();
    }
    private void ScheduledAudit(Guid seriesId, int added) => store.Add(new AuditEvent
    {
        UserId = user.Id, Action = "RecurrenceHorizonExtended", EntityId = seriesId, CreatedAt = clock.GetUtcNow(),
        DataJson = JsonSerializer.Serialize(new { source = "scheduled", occurrencesAdded = added })
    });
    public const string CardDueCategory = "Credit card";
    public const string EndFeeCategory = "End of term";
    // BG-63 validation: the end date is on or after the first due date, and a fee needs an end date.
    private static void ApplyEndOfTerm(Debt debt, DateOnly firstDue, DateOnly? endsOn, long? feeMinor, string? label, bool replacesLast)
    {
        Rules.Require(endsOn is null || endsOn >= firstDue && endsOn <= firstDue.AddYears(50), "INVALID_END_DATE",
            "Choose an end date on or after the next due date.");
        Rules.Require(feeMinor is null || endsOn is not null, "END_DATE_REQUIRED", "Add the end date the end-of-term amount is due.");
        if (feeMinor is { } fee) Rules.Money(fee, true);
        var cleanLabel = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        Rules.Require(cleanLabel is null || cleanLabel.Length <= 40, "INVALID_LABEL", "Use a label of 40 characters or fewer.");
        debt.EndsOn = endsOn;
        debt.EndFeeMinor = feeMinor;
        debt.EndFeeLabel = feeMinor is null ? null : cleanLabel ?? "End-of-term payment";
        debt.EndFeeReplacesLast = feeMinor is not null && replacesLast;
    }
    private static IEnumerable<DateOnly> RegularDueDates(Debt debt, DateOnly first, DateOnly horizon)
    {
        var stop = debt.EndsOn is { } ends && ends < horizon ? ends : horizon;
        if (stop < first) return [];
        return Recurrence.Expand(first, debt.Frequency, stop)
            .Where(d => !(debt.EndFeeReplacesLast && d == debt.EndsOn));
    }
    private void AddEndFee(Debt debt)
    {
        if (debt.EndFeeMinor is not { } fee || debt.EndsOn is not { } ends || ends < Today) return;
        store.Add(new Obligation { UserId = user.Id, SeriesId = Guid.NewGuid(), DebtId = debt.Id, Name = $"{debt.Name} · {debt.EndFeeLabel}",
            Kind = ObligationKind.DebtMinimum, AmountMinor = fee, DueOn = ends, Category = EndFeeCategory });
    }
    private static RuleViolation Missing() => new("NOT_FOUND", "Record not found.", 404);
}
