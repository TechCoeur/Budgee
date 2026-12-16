using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
namespace Budgee.Application.Planning;

public sealed record CreateWallet(long AvailableMinor, long BufferMinor, long PlannedSavingsMinor);
public sealed record CreateIncome(string Name, long AmountMinor, DateOnly FirstOn, Frequency Frequency);
public sealed record CreateExpense(string Name, long AmountMinor, DateOnly FirstOn, Frequency Frequency, bool Essential, string Category = "Other", bool IsVariable = false);
public sealed record ChangeFutureExpense(long AmountMinor, bool Essential, string Category, bool IsVariable);
public sealed record CreateDebt(string Name, long BalanceMinor, long MinimumMinor, int? AnnualRateBps, DateOnly DueOn, string Type = "Other", Frequency Frequency = Frequency.Once);
public sealed record ChangeFutureDebt(long MinimumMinor, DateOnly DueOn, int? AnnualRateBps, string Type, Frequency Frequency);
public sealed record CorrectDebtBalance(long NewBalanceMinor, string Reason);
public sealed record ConfirmPayment(long AmountMinor, long? PrincipalMinor = null, long? InterestMinor = null, long? FeesMinor = null, bool AllocationUnknown = false,
    bool ReportedActual = false, DateOnly? ActualOn = null, string? Reason = null);
public sealed record ConfirmExtraDebtPayment(long AmountMinor, long? PrincipalMinor = null, long? InterestMinor = null, long? FeesMinor = null, bool AllocationUnknown = false, DateOnly? ActualOn = null);
public sealed record ReversePayment(string Reason);
public sealed record CorrectPayment(CorrectionKind Kind, long AmountMinor, long? PrincipalMinor, string Reason);
public sealed record SetReservation(long AmountMinor);
public sealed record MutationResult(Guid Id);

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
    public async Task<MutationResult> CreateIncome(CreateIncome input, CancellationToken ct)
    {
        await Wallet(ct); var name = Rules.Name(input.Name); Rules.Money(input.AmountMinor, true); FutureDate(input.FirstOn);
        var seriesId = Guid.NewGuid();
        foreach (var date in Recurrence.Expand(input.FirstOn, input.Frequency, Today.AddDays(366)))
            store.Add(new IncomeEvent { UserId = user.Id, SourceId = seriesId, Name = name, AmountMinor = input.AmountMinor, ExpectedOn = date });
        Audit("IncomeScheduled", seriesId); return new(seriesId);
    }
    public async Task<MutationResult> CreateExpense(CreateExpense input, CancellationToken ct)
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
                Category = category, IsVariable = input.IsVariable
            });
        Audit("ExpenseScheduled", seriesId); return new(seriesId);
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
        store.Add(debt);
        var seriesId = Guid.NewGuid();
        foreach (var date in Recurrence.Expand(input.DueOn, input.Frequency, Today.AddDays(366)))
            store.Add(new Obligation { UserId = user.Id, SeriesId = seriesId, DebtId = debt.Id, Name = name, Kind = ObligationKind.DebtMinimum, AmountMinor = input.MinimumMinor, DueOn = date });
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
        var old = await store.List<Obligation>(o => o.DebtId == id && o.DueOn >= Today && !o.IsCancelled, ct);
        Rules.Require(old.All(o => o.ReservedMinor == 0), "PROTECTED_DEBT", "Release future debt reservations before rescheduling.", 409);
        var dates = Recurrence.Expand(input.DueOn, input.Frequency, Today.AddDays(366));
        var historical = await store.List<Obligation>(o => o.DebtId == id, ct);
        foreach (var item in old.Where(o => o.PaidMinor == 0)) item.IsCancelled = true;
        debt.MinimumMinor = input.MinimumMinor; debt.AnnualRateBps = input.AnnualRateBps; debt.Type = type;
        debt.NextDueOn = input.DueOn; debt.Frequency = input.Frequency;
        var seriesId = Guid.NewGuid();
        foreach (var date in dates.Where(d => !historical.Any(o => o.DueOn == d && o.PaidMinor > 0)))
            store.Add(new Obligation { UserId = user.Id, SeriesId = seriesId, DebtId = id, Name = debt.Name, Kind = ObligationKind.DebtMinimum, AmountMinor = input.MinimumMinor, DueOn = date });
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
    public async Task<MutationResult> ConfirmIncome(Guid id, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        var income = await store.Find<IncomeEvent>(id, ct) ?? throw Missing();
        Rules.Require(income.ConfirmedAt is null, "ALREADY_CONFIRMED", "This income is already confirmed.", 409);
        wallet.AvailableMinor = Rules.Ledger(checked(wallet.AvailableMinor + income.AmountMinor));
        income.ConfirmedAt = clock.GetUtcNow(); Audit("IncomeConfirmed", id); return new(id);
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
        item.ReservedMinor = input.ReportedActual ? 0 : Math.Max(0, item.ReservedMinor - input.AmountMinor);
        var payment = new Payment { UserId = user.Id, ObligationId = id, AmountMinor = input.AmountMinor,
            PrincipalMinor = input.PrincipalMinor, InterestMinor = input.InterestMinor, FeesMinor = input.FeesMinor,
            AllocationUnknown = input.AllocationUnknown, ActualOn = actualOn, Reason = reason, ConfirmedAt = clock.GetUtcNow() };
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
        var safe = (await Forecast(Today.AddDays(90), ct)).SafeToSpendMinor;
        Rules.Require(input.AmountMinor <= safe, "PROTECTED_CASH", "Extra repayment exceeds money available after planned commitments.", 409);
        var item = new Obligation { UserId = user.Id, SeriesId = Guid.NewGuid(), DebtId = id, Name = debt.Name,
            Kind = ObligationKind.DebtAdditional, AmountMinor = input.AmountMinor, DueOn = Today };
        store.Add(item);
        return await Pay(item.Id, new(input.AmountMinor, input.PrincipalMinor, input.InterestMinor, input.FeesMinor, input.AllocationUnknown, ActualOn: input.ActualOn), ct);
    }
    public async Task<MutationResult> Reserve(Guid id, SetReservation input, CancellationToken ct)
    {
        var wallet = await Wallet(ct); Rules.Money(input.AmountMinor);
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(!item.IsCancelled, "CANCELLED", "This expense was cancelled.", 409);
        Rules.Require(input.AmountMinor <= item.RemainingMinor, "EXCESS_RESERVATION", "Reservation exceeds the unpaid amount.", 409);
        var totalOthers = (await store.List<Obligation>(o => o.Id != id, ct)).Sum(o => o.ReservedMinor);
        Rules.Require(checked(totalOthers + input.AmountMinor) <= wallet.AvailableMinor, "INSUFFICIENT_CASH", "Reservations exceed confirmed cash.", 409);
        item.ReservedMinor = input.AmountMinor; Audit("ReservationUpdated", id); return new(id);
    }
    public async Task<ForecastResult> Forecast(DateOnly end, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        return Domain.Planning.Forecast.Calculate(new(wallet.AvailableMinor, wallet.BufferMinor, wallet.PlannedSavingsMinor, Today, end,
            await store.List<IncomeEvent>(i => i.ConfirmedAt == null && i.ExpectedOn >= Today && i.ExpectedOn <= end, ct),
            await store.List<Obligation>(o => !o.IsCancelled && (o.DueOn <= end || o.ReservedMinor > 0) && o.PaidMinor < o.AmountMinor, ct)));
    }
    private static RuleViolation Missing() => new("NOT_FOUND", "Record not found.", 404);
}
