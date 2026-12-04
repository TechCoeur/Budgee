using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
namespace Budgee.Application.Planning;

// BG-56: record, review and report payments from inside a specific debt or loan.
public sealed record ReceiptUpload(string FileName, string ContentType, byte[] Data);
public sealed record RecordDebtPayment(long AmountMinor, DateOnly? ActualOn = null, Guid? ObligationId = null,
    long? PrincipalMinor = null, long? InterestMinor = null, long? FeesMinor = null, bool AllocationUnknown = false,
    string? Reference = null, ReceiptUpload? Receipt = null);

public sealed record DebtPaymentCorrectionView(Guid Id, string Kind, long AmountMinor, long? PrincipalMinor, string Reason, DateTimeOffset ConfirmedAt);
public sealed record DebtPaymentView(Guid Id, DateOnly ActualOn, long AmountMinor, long? PrincipalMinor, long? InterestMinor, long? FeesMinor,
    bool AllocationUnknown, string PrincipalImpact, string? Reference, bool HasReceipt, DateTimeOffset ConfirmedAt,
    Guid ObligationId, string ObligationKind, DateOnly ObligationDueOn, IReadOnlyList<DebtPaymentCorrectionView> Corrections,
    long CorrectedMinor, long NetAmountMinor, string Status);
public sealed record DebtPaymentHistory(Guid DebtId, string Name, long VerifiedPrincipalMinor, IReadOnlyList<DebtPaymentView> Payments);

public sealed record DebtDueView(Guid ObligationId, DateOnly DueOn, long AmountMinor, long PaidMinor, string Status);
public sealed record DebtReportEvent(DateOnly On, string Kind, Guid Id, long AmountMinor, long? PrincipalMinor, long? InterestMinor,
    long? FeesMinor, bool AllocationUnknown, Guid? PaymentId, string Note);
public sealed record DebtPaymentReport(Guid DebtId, string Name, DateOnly From, DateOnly To,
    long TotalPaidMinor, long KnownPrincipalMinor, long InterestMinor, long FeesMinor, long UnknownAllocationMinor,
    long CorrectionsMinor, long RestoredPrincipalMinor, long NetPaidMinor, long NetKnownPrincipalReductionMinor,
    long BalanceAdjustmentMinor, long RemainingVerifiedPrincipalMinor, DateOnly RemainingAsOf,
    long DueMinor, long PaidTowardDueMinor, IReadOnlyList<DebtDueView> Due, IReadOnlyList<DebtReportEvent> Events,
    IReadOnlyList<string> Uncertainties, DateTimeOffset CalculatedAt);

public sealed class DebtPaymentService(IBudgetStore store, ICurrentUser user, TimeProvider clock, BudgetService budget)
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private static DateOnly LocalDate(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Manila).DateTime);
    private static RuleViolation Missing(string what = "Debt") => new("NOT_FOUND", $"{what} not found.", 404);

    public async Task<MutationResult> Record(Guid debtId, RecordDebtPayment input, CancellationToken ct)
    {
        var debt = await store.Find<Debt>(debtId, ct) ?? throw Missing();
        Rules.Money(input.AmountMinor, true);
        // Validate the receipt before any financial change so a bad upload changes nothing.
        if (input.Receipt is { } receipt)
            Rules.Require(Rules.IsImage(receipt.FileName ?? "", receipt.ContentType ?? "", receipt.Data),
                "INVALID_RECEIPT", "Choose a JPEG or PNG receipt under 2 MB.");
        var actualOn = input.ActualOn ?? budget.Today;
        Rules.Require(actualOn <= budget.Today && actualOn >= budget.Today.AddDays(-366), "INVALID_DATE", "Choose a payment date within the past year.");
        Guid obligationId;
        if (input.ObligationId is { } scheduledId)
        {
            var scheduled = await store.Find<Obligation>(scheduledId, ct);
            Rules.Require(scheduled is not null && scheduled.DebtId == debtId && !scheduled.IsCancelled && scheduled.RemainingMinor > 0,
                "INVALID_OBLIGATION", "Choose an unpaid scheduled payment for this debt.", 409);
            Rules.Require(input.AmountMinor <= scheduled!.RemainingMinor, "OVERPAYMENT",
                "This is more than the scheduled amount left. Record the extra as a separate additional payment.", 409);
            obligationId = scheduledId;
        }
        else
        {
            // An additional payment that already happened. Unlike the forward-looking extra-payment
            // suggestion, a recorded fact is not limited by projected safe-to-spend.
            Rules.Require(input.AmountMinor <= debt.BalanceMinor || !input.AllocationUnknown && input.PrincipalMinor <= debt.BalanceMinor,
                "OVERPAYMENT", "Payment exceeds the recorded debt balance.", 409);
            var extra = new Obligation { UserId = user.Id, SeriesId = Guid.NewGuid(), DebtId = debtId, Name = debt.Name,
                Kind = ObligationKind.DebtAdditional, AmountMinor = input.AmountMinor, DueOn = actualOn };
            store.Add(extra);
            obligationId = extra.Id;
        }
        var result = await budget.Pay(obligationId, new ConfirmPayment(input.AmountMinor, input.PrincipalMinor, input.InterestMinor,
            input.FeesMinor, input.AllocationUnknown, ActualOn: actualOn, Reference: input.Reference), ct);
        if (input.Receipt is { } upload)
        {
            var payment = await store.Find<Payment>(result.Id, ct) ?? throw Missing("Payment");
            payment.HasReceipt = true;
            store.Add(new PaymentReceipt { UserId = user.Id, PaymentId = payment.Id, FileName = upload.FileName.Trim(),
                ContentType = upload.ContentType, Data = upload.Data });
            store.Add(new AuditEvent { UserId = user.Id, Action = "PaymentReceiptAttached", EntityId = payment.Id, CreatedAt = clock.GetUtcNow() });
        }
        return result;
    }

    public async Task<PaymentReceipt> Receipt(Guid paymentId, CancellationToken ct)
    {
        // Tenant filters and row-level security make another user's payment indistinguishable from a missing one.
        _ = await store.Find<Payment>(paymentId, ct) ?? throw Missing("Receipt");
        return (await store.List<PaymentReceipt>(x => x.PaymentId == paymentId, ct)).SingleOrDefault() ?? throw Missing("Receipt");
    }

    private async Task<(Debt Debt, List<Obligation> Obligations, List<Payment> Payments, List<PaymentCorrection> Corrections)> Load(Guid debtId, CancellationToken ct)
    {
        var debt = await store.Find<Debt>(debtId, ct) ?? throw Missing();
        var obligations = await store.List<Obligation>(o => o.DebtId == debtId, ct);
        var ids = obligations.Select(o => o.Id).ToList();
        var payments = await store.List<Payment>(p => ids.Contains(p.ObligationId), ct);
        var paymentIds = payments.Select(p => p.Id).ToList();
        var corrections = await store.List<PaymentCorrection>(c => paymentIds.Contains(c.OriginalPaymentId), ct);
        return (debt, obligations.ToList(), payments.ToList(), corrections.ToList());
    }

    public async Task<DebtPaymentHistory> History(Guid debtId, CancellationToken ct)
    {
        var (debt, obligations, payments, corrections) = await Load(debtId, ct);
        var byId = obligations.ToDictionary(o => o.Id);
        var views = payments.OrderByDescending(p => p.ActualOn).ThenByDescending(p => p.ConfirmedAt).Select(p =>
        {
            var linked = corrections.Where(c => c.OriginalPaymentId == p.Id).OrderBy(c => c.ConfirmedAt)
                .Select(c => new DebtPaymentCorrectionView(c.Id, c.Kind.ToString(), c.AmountMinor, c.PrincipalMinor, c.Reason, c.ConfirmedAt)).ToList();
            var corrected = linked.Sum(c => c.AmountMinor);
            var obligation = byId[p.ObligationId];
            return new DebtPaymentView(p.Id, p.ActualOn, p.AmountMinor, p.PrincipalMinor, p.InterestMinor, p.FeesMinor, p.AllocationUnknown,
                p.AllocationUnknown || p.PrincipalMinor is null ? "unknown" : "known", p.Reference, p.HasReceipt, p.ConfirmedAt,
                obligation.Id, obligation.Kind.ToString(), obligation.DueOn, linked, corrected, p.AmountMinor - corrected,
                linked.Any(c => c.Kind == nameof(CorrectionKind.Reversal)) ? "reversed" : corrected > 0 ? "corrected" : "confirmed");
        }).ToList();
        return new(debt.Id, debt.Name, debt.BalanceMinor, views);
    }

    public async Task<DebtPaymentReport> Report(Guid debtId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var today = budget.Today;
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        Rules.Require(start <= end && end.DayNumber - start.DayNumber <= 366, "INVALID_PERIOD", "Choose a report period of up to one year.");
        var (debt, obligations, payments, corrections) = await Load(debtId, ct);
        bool Inside(DateOnly date) => date >= start && date <= end;
        var periodPayments = payments.Where(p => Inside(p.ActualOn)).ToList();
        var periodCorrections = corrections.Where(c => Inside(LocalDate(c.ConfirmedAt))).ToList();
        var adjustments = (await store.List<DebtBalanceCorrection>(x => x.DebtId == debtId, ct))
            .Where(x => Inside(LocalDate(x.ConfirmedAt))).ToList();

        var total = periodPayments.Sum(p => p.AmountMinor);
        var known = periodPayments.Where(p => !p.AllocationUnknown).Sum(p => p.PrincipalMinor ?? 0);
        var interest = periodPayments.Sum(p => p.InterestMinor ?? 0);
        var fees = periodPayments.Sum(p => p.FeesMinor ?? 0);
        var unknown = periodPayments.Where(p => p.AllocationUnknown || p.PrincipalMinor is null).Sum(p => p.AmountMinor);
        var corrected = periodCorrections.Sum(c => c.AmountMinor);
        var restored = periodCorrections.Sum(c => c.PrincipalMinor ?? 0);
        var adjustment = adjustments.Sum(a => a.NewBalanceMinor - a.PreviousBalanceMinor);

        var due = obligations.Where(o => !o.IsCancelled && o.Kind != ObligationKind.DebtAdditional && Inside(o.DueOn))
            .OrderBy(o => o.DueOn).ThenBy(o => o.Id)
            .Select(o => new DebtDueView(o.Id, o.DueOn, o.AmountMinor, o.PaidMinor,
                o.PaidMinor >= o.AmountMinor ? "paid" : o.DueOn < today ? (o.PaidMinor > 0 ? "partially_paid_overdue" : "overdue")
                    : o.PaidMinor > 0 ? "partially_paid" : "scheduled"))
            .ToList();

        var events = periodPayments.Select(p => new DebtReportEvent(p.ActualOn, "payment", p.Id, p.AmountMinor, p.AllocationUnknown ? null : p.PrincipalMinor,
                p.InterestMinor, p.FeesMinor, p.AllocationUnknown, null, p.AllocationUnknown ? "Principal and interest split unknown" : ""))
            .Concat(periodCorrections.Select(c => new DebtReportEvent(LocalDate(c.ConfirmedAt), c.Kind.ToString().ToLowerInvariant(), c.Id,
                -c.AmountMinor, c.PrincipalMinor is { } principal ? -principal : null, null, null, false, c.OriginalPaymentId, c.Reason)))
            .Concat(adjustments.Select(a => new DebtReportEvent(LocalDate(a.ConfirmedAt), "balance_adjustment", a.Id,
                a.NewBalanceMinor - a.PreviousBalanceMinor, null, null, null, false, null, a.Reason)))
            .OrderBy(e => e.On).ThenBy(e => e.Kind).ThenBy(e => e.Id).ToList();

        var uncertainties = new List<string>();
        if (unknown > 0)
            uncertainties.Add($"PHP {unknown / 100m:N2} was paid with an unknown principal and interest split. It is not counted as a principal reduction until your creditor statement confirms it; record that with a balance correction.");
        if (adjustments.Count > 0)
            uncertainties.Add("The balance was corrected during this period. Remaining principal reflects the corrected balance.");
        if (periodCorrections.Any(c => c.PrincipalMinor is null))
            uncertainties.Add("A correction in this period did not restore a known principal amount.");
        if (end < today)
            uncertainties.Add("Remaining verified principal is today's recorded balance, not the balance on the last day of the period.");

        return new(debt.Id, debt.Name, start, end, total, known, interest, fees, unknown, corrected, restored,
            total - corrected, known - restored, adjustment, debt.BalanceMinor, today,
            due.Sum(d => d.AmountMinor), due.Sum(d => d.PaidMinor), due, events, uncertainties, clock.GetUtcNow());
    }
}
