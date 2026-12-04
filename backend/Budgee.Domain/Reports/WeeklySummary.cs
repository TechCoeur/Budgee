using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Savings;

namespace Budgee.Domain.Reports;

public sealed record PaymentFact(Payment Payment, Obligation Obligation);
public sealed record CorrectionFact(PaymentCorrection Correction, Payment Original, Obligation Obligation);
public sealed record WeeklyInput(DateOnly WeekStart, TimeZoneInfo Zone, DateOnly AsOf,
    IReadOnlyList<PaymentFact> Payments, IReadOnlyList<CorrectionFact> Corrections,
    IReadOnlyList<IncomeEvent> Income, IReadOnlyList<SavingsContribution> Savings,
    IReadOnlyList<Obligation> OpenObligations, IReadOnlyList<Shortage> Shortages);

public sealed record CorrectionLink(Guid CorrectionId, Guid OriginalPaymentId, string Kind, string Category,
    long AmountMinor, long? PrincipalRestoredMinor, DateOnly OriginalActualOn, bool OriginalInThisWeek);
public sealed record Reconciliation(long GrossPaymentsMinor, long CorrectionsMinor, long NetOutflowMinor);
public sealed record ProjectedItem(Guid Id, string Name, DateOnly On, long AmountMinor);
public sealed record Projection(DateOnly AsOf, DateOnly Through, long ExpectedIncomeMinor, IReadOnlyList<ProjectedItem> ExpectedIncome,
    long UpcomingObligationsMinor, IReadOnlyList<ProjectedItem> UpcomingObligations, IReadOnlyList<Shortage> Shortages);
public sealed record NextAction(string Code, int Count, string Message);
public sealed record WeeklyDetail(string CorrectionPolicy, Reconciliation Reconciliation, IReadOnlyList<CorrectionLink> Corrections,
    Projection Projection, IReadOnlyList<NextAction> NextActions);

// Correction policy v1: a payment counts in the local week of its actual date. A linked
// reversal/refund/adjustment counts, as a reduction, in the local week it was confirmed,
// and is shown linked to its original payment rather than as an unrelated expense. Summed
// over weeks, net outflow therefore equals ledger payments minus ledger corrections.
public static class WeeklySummary
{
    public const int PolicyVersion = 1;
    public const string CorrectionPolicy =
        "Payments count in the week of their actual date. Reversals, refunds and adjustments reduce outflow in the week they were confirmed and stay linked to the original payment.";

    public static DateOnly WeekStartOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    public static DateOnly LocalDate(DateTimeOffset instant, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    public static (WeeklyReport Report, WeeklyDetail Detail) Calculate(WeeklyInput input)
    {
        if (input.WeekStart != WeekStartOf(input.WeekStart)) throw new ArgumentException("Weeks start on Monday.");
        var end = input.WeekStart.AddDays(6);
        bool InWeek(DateOnly d) => d >= input.WeekStart && d <= end;
        DateOnly PaidOn(Payment p) => p.ActualOn == DateOnly.MinValue ? LocalDate(p.ConfirmedAt, input.Zone) : p.ActualOn;

        var payments = input.Payments.Where(f => InWeek(PaidOn(f.Payment))).GroupBy(f => f.Payment.Id).Select(g => g.First()).ToList();
        var corrections = input.Corrections.Where(f => InWeek(LocalDate(f.Correction.ConfirmedAt, input.Zone)))
            .GroupBy(f => f.Correction.Id).Select(g => g.First()).ToList();
        var report = new WeeklyReport { WeekStart = input.WeekStart, WeekEnd = end, Timezone = input.Zone.Id, PolicyVersion = PolicyVersion };
        foreach (var (payment, obligation) in payments)
        {
            if (obligation.DebtId is null) { report.ExpensePaymentsMinor += payment.AmountMinor; continue; }
            report.DebtPaymentsMinor += payment.AmountMinor;
            if (payment.AllocationUnknown || payment.PrincipalMinor is null) { report.DebtUnallocatedMinor += payment.AmountMinor; continue; }
            report.DebtPrincipalMinor += payment.PrincipalMinor.Value;
            report.DebtInterestMinor += payment.InterestMinor ?? 0;
            report.DebtFeesMinor += payment.FeesMinor ?? 0;
        }
        var links = new List<CorrectionLink>();
        foreach (var (correction, original, obligation) in corrections)
        {
            report.CorrectionsMinor += correction.AmountMinor;
            if (obligation.DebtId is not null) report.DebtPrincipalMinor -= correction.PrincipalMinor ?? 0;
            links.Add(new(correction.Id, original.Id, correction.Kind.ToString(), obligation.DebtId is null ? "Expense" : "Debt",
                correction.AmountMinor, correction.PrincipalMinor, PaidOn(original), InWeek(PaidOn(original))));
        }
        report.PaymentCount = payments.Count;
        report.CorrectionCount = corrections.Count;
        var gross = report.ExpensePaymentsMinor + report.DebtPaymentsMinor;
        report.NetOutflowMinor = gross - report.CorrectionsMinor;

        foreach (var income in input.Income.Where(i => i.ConfirmedAt is not null))
        {
            var receivedOn = income.ReceivedOn ?? LocalDate(income.ConfirmedAt!.Value, input.Zone);
            if (InWeek(receivedOn)) report.IncomeReceivedMinor += income.ActualAmountMinor ?? income.AmountMinor;
        }
        foreach (var saving in input.Savings.Where(s => InWeek(LocalDate(s.ConfirmedAt, input.Zone))))
        {
            if (saving.OriginalContributionId is null) report.SavingsContributedMinor += saving.AmountMinor;
            else report.SavingsCorrectedMinor += saving.AmountMinor;
        }

        // Outlook from the generation day. Never mixed into the historical totals above.
        var through = input.AsOf.AddDays(6);
        var expected = input.Income.Where(i => i.ConfirmedAt is null && i.CancelledAt is null && i.ExpectedOn >= input.AsOf && i.ExpectedOn <= through)
            .OrderBy(i => i.ExpectedOn).Select(i => new ProjectedItem(i.Id, i.Name, i.ExpectedOn, i.AmountMinor)).ToList();
        var open = input.OpenObligations.Where(o => !o.IsCancelled && o.RemainingMinor > 0).ToList();
        var upcoming = open.Where(o => o.DueOn >= input.AsOf && o.DueOn <= through).OrderBy(o => o.DueOn)
            .Select(o => new ProjectedItem(o.Id, o.Name, o.DueOn, o.RemainingMinor)).ToList();
        var projection = new Projection(input.AsOf, through, expected.Sum(i => i.AmountMinor), expected,
            upcoming.Sum(o => o.AmountMinor), upcoming, input.Shortages.Where(s => s.On <= through).ToList());

        var actions = new List<NextAction>();
        void Add(string code, int count, string message) { if (count > 0) actions.Add(new(code, count, message)); }
        Add("CONFIRM_PAST_INCOME", input.Income.Count(i => i.ConfirmedAt is null && i.CancelledAt is null && i.ExpectedOn < input.AsOf),
            "Confirm or edit expected income whose date has passed.");
        Add("REVIEW_OVERDUE", open.Count(o => o.DueOn < input.AsOf), "Review payments that are past their due date.");
        Add("REVIEW_SHORTAGE", projection.Shortages.Count, "Review your plan: money may run short in the next 7 days.");
        Add("PAY_UPCOMING", upcoming.Count, "Check the payments due in the next 7 days.");
        Add("ALLOCATE_DEBT_PAYMENTS", payments.Count(f => f.Obligation.DebtId is not null && (f.Payment.AllocationUnknown || f.Payment.PrincipalMinor is null)),
            "Add the creditor's principal and interest split for debt payments marked unknown.");

        var detail = new WeeklyDetail(CorrectionPolicy, new(gross, report.CorrectionsMinor, report.NetOutflowMinor), links, projection, actions);
        return (report, detail);
    }
}
