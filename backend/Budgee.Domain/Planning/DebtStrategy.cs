using System.Globalization;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
namespace Budgee.Domain.Planning;

public enum DebtStrategyKind { Snowball, Avalanche }
public sealed record DebtTerms(Guid Id, string Name, long BalanceMinor, long MinimumMinor, int? AnnualRateBps, Frequency Frequency, DateOnly? EndsOn = null);
public sealed record DebtSafety(long SafeToSpendMinor, int ShortageCount, DateOnly HorizonEnd);
public sealed record DebtPayoff(Guid DebtId, string Name, int Order, long BalanceMinor, int? AnnualRateBps,
    long MonthlyMinimumMinor, int? PayoffMonths, string? PayoffMonth, long? InterestMinor, IReadOnlyList<string> Missing);
public sealed record DebtStrategyResult(DebtStrategyKind Strategy, DateOnly AsOf, long SuggestedExtraNowMinor,
    Guid? TargetDebtId, string SafetyReason, long MonthlyExtraMinor, bool ProjectionAvailable,
    int? DebtFreeMonths, string? DebtFreeMonth, long? TotalInterestMinor, IReadOnlyList<DebtPayoff> Debts,
    IReadOnlyList<string> Assumptions);

// BG-36. Pure guidance: orders optional extra repayments by snowball (smallest balance)
// or avalanche (highest known rate), suggests an extra amount only from today's
// safe-to-spend after every protected commitment, and projects payoff dates only when
// every debt has known terms. It never records payments or changes creditor terms.
public static class DebtStrategy
{
    public const int MaximumMonths = 600;

    public static IReadOnlyList<DebtTerms> Order(IEnumerable<DebtTerms> debts, DebtStrategyKind strategy)
    {
        var open = debts.Where(d => d.BalanceMinor > 0);
        return (strategy == DebtStrategyKind.Snowball
            ? open.OrderBy(d => d.BalanceMinor)
                .ThenByDescending(d => d.AnnualRateBps ?? -1)
            // Unknown rates cannot be ranked by interest cost, so they follow the known ones.
            : open.OrderBy(d => d.AnnualRateBps is null ? 1 : 0)
                .ThenByDescending(d => d.AnnualRateBps ?? 0)
                .ThenBy(d => d.BalanceMinor))
            .ThenBy(d => d.Name, StringComparer.Ordinal).ThenBy(d => d.Id).ToList();
    }

    // Converts a recurring minimum to an average monthly amount. One-off minimums have no
    // recurring repayment rule, so a payoff date cannot be projected from them.
    public static long? MonthlyMinimum(DebtTerms debt) => debt.Frequency switch
    {
        Frequency.Monthly => debt.MinimumMinor,
        Frequency.Semimonthly => checked(debt.MinimumMinor * 2),
        Frequency.Biweekly => RoundDiv(checked(debt.MinimumMinor * 26), 12),
        Frequency.Weekly => RoundDiv(checked(debt.MinimumMinor * 52), 12),
        _ => null
    };

    public static DebtStrategyResult Plan(IReadOnlyList<DebtTerms> debts, DebtStrategyKind strategy,
        long monthlyExtraMinor, DebtSafety safety, DateOnly today)
    {
        Rules.Money(monthlyExtraMinor);
        foreach (var d in debts) { Rules.Money(d.BalanceMinor); Rules.Money(d.MinimumMinor); }
        var ordered = Order(debts, strategy);

        // Protected commitments first: no optional repayment while any commitment is short.
        Guid? target = ordered.FirstOrDefault()?.Id;
        long suggested; string reason;
        if (ordered.Count == 0) { suggested = 0; reason = "You have no recorded debt balance."; }
        else if (safety.ShortageCount > 0)
        {
            suggested = 0;
            reason = "An upcoming bill or debt minimum is not fully funded, so no extra repayment is suggested.";
        }
        else
        {
            suggested = Math.Min(Math.Max(0, safety.SafeToSpendMinor), ordered[0].BalanceMinor);
            reason = suggested > 0
                ? $"Safe to spend after protecting bills, minimums, buffer and savings through {safety.HorizonEnd:yyyy-MM-dd}."
                : "Nothing is left after protecting bills, minimums, buffer and savings.";
        }

        var missing = ordered.ToDictionary(d => d.Id, d =>
        {
            var gaps = new List<string>();
            if (d.AnnualRateBps is null) gaps.Add("Interest rate is unknown.");
            if (MonthlyMinimum(d) is null) gaps.Add("Repayment schedule is one-off, so there is no regular minimum.");
            else if (d.MinimumMinor == 0) gaps.Add("Minimum payment is zero.");
            return gaps;
        });
        var projectable = missing.Values.All(g => g.Count == 0);
        var months = new Dictionary<Guid, int>();
        var interest = new Dictionary<Guid, long>();
        var neverPays = false;
        if (projectable && ordered.Count > 0)
        {
            var balance = ordered.ToDictionary(d => d.Id, d => d.BalanceMinor);
            foreach (var d in ordered) interest[d.Id] = 0;
            for (var month = 1; month <= MaximumMonths && balance.Values.Any(b => b > 0); month++)
            {
                // Each month: interest accrues, every open debt gets its minimum, and the
                // extra plus minimums freed by paid-off debts go to the first open target.
                var pool = monthlyExtraMinor;
                foreach (var d in ordered)
                {
                    if (balance[d.Id] == 0) { pool = checked(pool + MonthlyMinimum(d)!.Value); continue; }
                    var charge = RoundDiv(checked(balance[d.Id] * d.AnnualRateBps!.Value), 120_000);
                    interest[d.Id] = checked(interest[d.Id] + charge);
                    balance[d.Id] = checked(balance[d.Id] + charge);
                    var pay = Math.Min(balance[d.Id], MonthlyMinimum(d)!.Value);
                    balance[d.Id] -= pay;
                    pool = checked(pool + MonthlyMinimum(d)!.Value - pay);
                    if (balance[d.Id] == 0) months[d.Id] = month;
                }
                foreach (var d in ordered)
                {
                    if (pool == 0) break;
                    if (balance[d.Id] == 0) continue;
                    var pay = Math.Min(balance[d.Id], pool);
                    balance[d.Id] -= pay; pool -= pay;
                    if (balance[d.Id] == 0) months[d.Id] = month;
                }
            }
            neverPays = balance.Values.Any(b => b > 0);
        }

        string Month(int m) => today.AddMonths(m).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var rows = ordered.Select((d, i) =>
        {
            int? m = projectable && months.TryGetValue(d.Id, out var v) ? v : null;
            var gaps = missing[d.Id].ToList();
            if (projectable && m is null)
                gaps.Add($"Payments do not clear this debt within {MaximumMonths / 12} years; the minimum may not cover interest.");
            // BG-63: a loan with an end date is settled by its final or end-of-term payment.
            if (d.EndsOn is { } ends && m is { } mEnd && today.AddMonths(mEnd) > ends)
                gaps.Add($"Projected payoff is after this loan's end date ({ends:yyyy-MM-dd}); check the end-of-term payment with your creditor.");
            return new DebtPayoff(d.Id, d.Name, i + 1, d.BalanceMinor, d.AnnualRateBps, MonthlyMinimum(d) ?? 0,
                m, m is { } mm ? Month(mm) : null, m is null ? null : interest[d.Id], gaps);
        }).ToList();
        var complete = projectable && !neverPays && ordered.Count > 0;
        int? debtFree = complete ? months.Values.Max() : null;
        return new(strategy, today, suggested, target, reason, monthlyExtraMinor, complete,
            debtFree, debtFree is { } df ? Month(df) : null, complete ? interest.Values.Sum() : null, rows,
            [
                strategy == DebtStrategyKind.Snowball
                    ? "Snowball pays the smallest recorded balance first; ties go to the higher known rate, then by name."
                    : "Avalanche pays the highest known interest rate first; unknown rates come last, ties go to the smaller balance, then by name.",
                "Required minimums, essential bills, your buffer and planned savings are protected before any extra repayment.",
                "Estimates use your recorded balances and yearly rates as simple monthly interest, rounded to the centavo, with no fees or penalties.",
                "Weekly, every-two-weeks and twice-monthly minimums are averaged per month. Each month's extra and any minimum freed by a paid-off debt go to the next debt in order.",
                "Payoff months are estimates that assume the same payments every month. Your creditor's statements are the actual amounts.",
                "Budgee does not contact creditors or change your payment arrangements."
            ]);
    }

    private static long RoundDiv(long value, long divisor) =>
        (long)Math.Round((decimal)value / divisor, MidpointRounding.AwayFromZero);
}
