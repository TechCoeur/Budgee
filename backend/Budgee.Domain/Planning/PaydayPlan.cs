using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
namespace Budgee.Domain.Planning;

// BG-55: group obligations into the interval that starts on a payday and ends the day
// before the next payday. Grouping is a read-only view: it never moves funds, confirms
// income or marks a payment complete. Funding and shortfalls come from the forecast's
// allocation engine so reservations and confirmed cash are never counted twice.
public sealed record PaydayIncomeLine(Guid Id, Guid SourceId, string Name, DateOnly ExpectedOn, long ExpectedMinor,
    long? ConfirmedMinor, DateOnly? ReceivedOn, bool IsPayday, string Status);
public sealed record PaydayObligationLine(Guid Id, string Name, string Kind, DateOnly DueOn, long AmountMinor, long PaidMinor,
    long RemainingMinor, long ReservedMinor, Guid? DebtId, bool Overdue, long ConfirmedFundedMinor, long ExpectedFundedMinor, long ShortfallMinor,
    string Type = PayableType.Other, bool CarriedOver = false);
// BG-64: what is still to be paid in an interval, by type. Paid amounts are excluded.
public sealed record PayableTotal(string Type, long RemainingMinor, int Count);
public static class PayableType
{
    public const string Bills = "bills", Cards = "cards", Debts = "debts", Loans = "loans", Other = "other";
    public static readonly string[] Order = [Bills, Cards, Debts, Loans, Other];
}
public sealed record PaydayShortage(Guid ObligationId, string Name, DateOnly DueOn, long ShortfallMinor);
public sealed record PaydayInterval(DateOnly? StartsOn, DateOnly EndsOn, bool IsCurrent,
    IReadOnlyList<PaydayIncomeLine> Income, long ExpectedIncomeMinor, long ConfirmedIncomeMinor,
    IReadOnlyList<PaydayObligationLine> Obligations, long TotalDueMinor, long PaidMinor, long RemainingDueMinor,
    long ProjectedRemainderMinor, long ShortfallMinor, IReadOnlyList<PaydayShortage> Shortages,
    long ToSetAsideMinor = 0, long CarriedOverMinor = 0, IReadOnlyList<PayableTotal>? Payables = null,
    IReadOnlyList<PaydaySetAside>? SetAsides = null, long SetAsideMinor = 0);
// BG-65: money set aside from this payday toward a planned early or bulk payment. Accumulated slots are
// earlier set-asides still protected today; they are shown in the current interval.
public sealed record PaydaySetAside(Guid PlanId, string Name, DateOnly On, long AmountMinor, bool Accumulated, long ShortfallMinor);
public sealed record PaydayPlanResult(string Currency, DateOnly AsOf, DateOnly HorizonEnd, long ConfirmedAvailableMinor,
    IReadOnlyList<DateOnly> Paydays, IReadOnlyList<PaydayInterval> Intervals, IReadOnlyList<string> Assumptions,
    DateTimeOffset? CalculatedAt = null);

public static class PaydayPlan
{
    /// <summary>The payday that starts the interval containing <paramref name="date"/>, or null before the first payday.</summary>
    public static DateOnly? IntervalStart(DateOnly date, IReadOnlyList<DateOnly> paydays)
    {
        DateOnly? start = null;
        foreach (var payday in paydays.Distinct().Order())
        {
            if (payday > date) break;
            start = payday;
        }
        return start;
    }

    /// <param name="income">Non-cancelled income events from before the current interval through the horizon, confirmed or not.</param>
    /// <param name="obligations">Non-cancelled obligations due through the horizon, paid or not.</param>
    /// <param name="funding">The forecast allocation for the same inputs.</param>
    /// <param name="debtTypes">Debt id to debt type (Loan, CreditCard, Other) so payables can be grouped by type.</param>
    public static PaydayPlanResult Build(DateOnly today, DateOnly horizonEnd, long availableMinor,
        IReadOnlyList<IncomeEvent> income, IReadOnlyList<Obligation> obligations, IReadOnlyList<FundingAllocation> funding,
        IReadOnlyDictionary<Guid, string>? debtTypes = null)
    {
        Rules.Require(horizonEnd >= today && horizonEnd <= today.AddDays(90), "INVALID_HORIZON", "Choose a forecast horizon of up to 90 days.");
        var live = income.Where(i => i.CancelledAt is null).ToList();
        var paydays = live.Where(i => i.IsPayday && i.ExpectedOn <= horizonEnd).Select(i => i.ExpectedOn).Distinct().Order().ToList();
        var currentStart = IntervalStart(today, paydays);
        var starts = new List<DateOnly?> { currentStart };
        starts.AddRange(paydays.Where(d => d > today).Select(d => (DateOnly?)d));
        var funded = funding.ToDictionary(f => f.ObligationId);
        var intervals = new List<PaydayInterval>();
        for (var index = 0; index < starts.Count; index++)
        {
            var start = starts[index];
            var end = index + 1 < starts.Count ? starts[index + 1]!.Value.AddDays(-1) : horizonEnd;
            var isCurrent = index == 0;
            bool Inside(DateOnly date) => (start is null || date >= start) && date <= end;

            var incomeLines = live.Where(i => Inside(i.ExpectedOn))
                .OrderBy(i => i.ExpectedOn).ThenBy(i => i.IsPayday ? 0 : 1).ThenBy(i => i.Id)
                .Select(i => new PaydayIncomeLine(i.Id, i.SourceId, i.Name, i.ExpectedOn, i.AmountMinor, i.ConfirmedAt is null ? null : i.ActualAmountMinor ?? i.AmountMinor,
                    i.ReceivedOn, i.IsPayday, i.ConfirmedAt is not null ? "confirmed" : i.ExpectedOn < today ? "late" : "expected"))
                .ToList();
            var confirmedIncome = incomeLines.Where(i => i.Status == "confirmed").Sum(i => i.ConfirmedMinor!.Value);
            // Late (unconfirmed, past-dated) income is shown but never counted as money.
            var expectedIncome = incomeLines.Where(i => i.Status == "expected").Sum(i => i.ExpectedMinor);

            var setAsideLines = obligations.Where(o => o.Kind == ObligationKind.SetAside && o.RemainingMinor > 0)
                .Where(o => o.DueOn <= today ? isCurrent : Inside(o.DueOn))
                .OrderBy(o => o.DueOn).ThenBy(o => o.Name).ThenBy(o => o.Id)
                .Select(o => new PaydaySetAside(o.SeriesId, o.Name, o.DueOn, o.RemainingMinor, o.DueOn <= today,
                    funded.TryGetValue(o.Id, out var f) ? f.ShortfallMinor : 0)).ToList();
            var setAside = setAsideLines.Sum(s => s.AmountMinor);
            // An unpaid overdue obligation is due now, so it belongs to the current interval.
            var obligationLines = obligations.Where(o => !o.IsCancelled && o.Kind != ObligationKind.SetAside)
                .Where(o => o.RemainingMinor > 0 && o.DueOn < today ? isCurrent : Inside(o.DueOn))
                .OrderBy(o => o.DueOn).ThenBy(o => (int)o.Kind).ThenBy(o => o.Id)
                .Select(o =>
                {
                    funded.TryGetValue(o.Id, out var f);
                    return new PaydayObligationLine(o.Id, o.Name, o.Kind.ToString(), o.DueOn, o.AmountMinor, o.PaidMinor, o.RemainingMinor,
                        o.ReservedMinor, o.DebtId, o.RemainingMinor > 0 && o.DueOn < today,
                        f?.ConfirmedMinor ?? 0, f?.ExpectedIncome.Sum(s => s.AmountMinor) ?? 0, f?.ShortfallMinor ?? 0,
                        TypeOf(o, debtTypes), o.RemainingMinor > 0 && start is { } s0 && o.DueOn < s0);
                }).ToList();
            var total = obligationLines.Sum(o => o.AmountMinor);
            var paid = obligationLines.Sum(o => o.PaidMinor);
            var shortages = obligationLines.Where(o => o.ShortfallMinor > 0)
                .Select(o => new PaydayShortage(o.Id, o.Name, o.DueOn, o.ShortfallMinor))
                .Concat(setAsideLines.Where(s => s.ShortfallMinor > 0)
                    .Select(s => new PaydayShortage(s.PlanId, $"Set aside for {s.Name}", s.On, s.ShortfallMinor))).ToList();
            var payables = PayableType.Order
                .Select(type => new PayableTotal(type, obligationLines.Where(o => o.Type == type).Sum(o => o.RemainingMinor),
                    obligationLines.Count(o => o.Type == type && o.RemainingMinor > 0)))
                .Where(p => p.Count > 0).ToList();
            intervals.Add(new(start, end, isCurrent, incomeLines, expectedIncome, confirmedIncome, obligationLines,
                total, paid, checked(total - paid), checked(confirmedIncome + expectedIncome - total - setAside),
                shortages.Sum(s => s.ShortfallMinor), shortages,
                ToSetAsideMinor: checked(total - paid + setAside),
                CarriedOverMinor: obligationLines.Where(o => o.CarriedOver).Sum(o => o.RemainingMinor),
                Payables: payables, SetAsides: setAsideLines, SetAsideMinor: setAside));
        }
        return new("PHP", today, horizonEnd, availableMinor, paydays, intervals,
            ["Each interval starts on a payday and ends the day before the next payday.",
             "Expected income is projected, never confirmed spendable cash. Late income is listed but not counted.",
             "Projected remainder is the interval's confirmed and expected income minus everything due in it.",
             "Shortfalls come from the funding plan, which uses reservations, confirmed cash and earlier expected income once each.",
             "Grouping never confirms income or marks a payment complete.",
             "To set aside is everything still unpaid in the interval, the same amounts the plan protects. Paid amounts are excluded.",
             "Unpaid items from an earlier period are carried over into the current period and labelled, not merged silently.",
             "Set-asides for planned payments are listed separately from bills and dues, included in To set aside, and protected once."]);
    }

    /// <summary>BG-64 payable type: card dues, loans, other debts, BG-62 bills, and other expenses.</summary>
    public static string TypeOf(Obligation o, IReadOnlyDictionary<Guid, string>? debtTypes)
    {
        if (o.DebtId is not { } debtId) return o.IsBill ? PayableType.Bills : PayableType.Other;
        var type = debtTypes is not null && debtTypes.TryGetValue(debtId, out var t) ? t : null;
        if (o.Category == "Credit card" || type == "CreditCard") return PayableType.Cards;
        return type == "Loan" ? PayableType.Loans : PayableType.Debts;
    }
}
