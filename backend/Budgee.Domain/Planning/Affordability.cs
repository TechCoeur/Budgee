using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
namespace Budgee.Domain.Planning;

public enum AffordabilityStatus { Safe, Constrained, AtRisk }
public sealed record AffectedCommitment(Guid ObligationId, string Name, string Kind, DateOnly On,
    long DeficitMinor, long AddedDeficitMinor);
public sealed record AffordabilityResult(string Currency, DateOnly AsOf, DateOnly HorizonEnd,
    long PurchaseMinor, DateOnly PurchaseOn, AffordabilityStatus Status,
    long SafeToSpendBeforeMinor, long SafeToSpendAfterMinor, long ProtectedFundsUsedMinor,
    long LowestProjectedBalanceBeforeMinor, long LowestProjectedBalanceAfterMinor,
    IReadOnlyList<AffectedCommitment> Affected, IReadOnlyList<string> Explanation,
    IReadOnlyList<string> Assumptions);

// BG-37 "Can I afford this?". A pure what-if: the purchase is added as a temporary
// optional outflow to a copy of the forecast input and both forecasts are compared.
// Nothing is saved, and expected income is never treated as money available today.
public static class Affordability
{
    public static readonly Guid HypotheticalId = Guid.Parse("00000000-0000-0000-0000-00000000a37f");

    public static AffordabilityResult Simulate(ForecastInput input, long purchaseMinor, DateOnly purchaseOn)
    {
        Rules.Money(purchaseMinor, true);
        Rules.Require(purchaseOn >= input.Today && purchaseOn <= input.HorizonEnd, "INVALID_DATE",
            "Choose a purchase date from today through the end of this plan.");
        var before = Forecast.Calculate(input);
        var purchase = new Obligation
        {
            Id = HypotheticalId, UserId = Guid.Empty, Name = "This purchase", Kind = ObligationKind.OtherExpense,
            AmountMinor = purchaseMinor, DueOn = purchaseOn, Category = "Simulation"
        };
        var after = Forecast.Calculate(input with { Obligations = [.. input.Obligations, purchase] });

        var names = after.Timeline.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var priorDeficit = before.Shortages.GroupBy(s => s.ObligationId).ToDictionary(g => g.Key, g => g.Max(s => s.AmountMinor));
        var affected = after.Shortages
            .Where(s => s.ObligationId != Guid.Empty)
            .Select(s =>
            {
                var added = s.AmountMinor - priorDeficit.GetValueOrDefault(s.ObligationId);
                var line = names.GetValueOrDefault(s.ObligationId);
                return new AffectedCommitment(s.ObligationId, line?.Name ?? "Commitment", line?.Kind ?? "Unknown",
                    s.On, s.AmountMinor, Math.Max(0, added));
            })
            .Where(a => a.AddedDeficitMinor > 0)
            .OrderBy(a => a.On).ThenBy(a => a.ObligationId == HypotheticalId ? 0 : 1).ThenBy(a => a.ObligationId)
            .ToList();

        // Money above today's safe-to-spend must come from protected funds: the buffer,
        // planned savings, or cash set aside for commitments that expected income may later replace.
        var protectedUsed = Math.Max(0, purchaseMinor - before.SafeToSpendMinor);
        var status = affected.Count > 0 ? AffordabilityStatus.AtRisk
            : protectedUsed > 0 ? AffordabilityStatus.Constrained : AffordabilityStatus.Safe;
        var explanation = new List<string>();
        switch (status)
        {
            case AffordabilityStatus.Safe:
                explanation.Add($"After this purchase, {Peso(after.SafeToSpendMinor)} stays safe to spend.");
                explanation.Add("Your bills, debt minimums, buffer and planned savings stay protected.");
                break;
            case AffordabilityStatus.Constrained:
                explanation.Add($"This is {Peso(protectedUsed)} more than your {Peso(before.SafeToSpendMinor)} safe to spend.");
                explanation.Add("No bill goes unpaid in this plan, but the purchase uses money set aside for your buffer, savings or upcoming commitments, and depends on expected income arriving on time.");
                break;
            default:
                foreach (var a in affected)
                    explanation.Add(a.ObligationId == HypotheticalId
                        ? $"You would be {Peso(a.AddedDeficitMinor)} short on {a.On:yyyy-MM-dd} to make this purchase."
                        : $"{a.Name} on {a.On:yyyy-MM-dd} would be {Peso(a.AddedDeficitMinor)} short.");
                explanation.Add("Expected income later does not count as money you have today.");
                break;
        }
        return new("PHP", input.Today, input.HorizonEnd, purchaseMinor, purchaseOn, status,
            before.SafeToSpendMinor, after.SafeToSpendMinor, protectedUsed,
            before.LowestProjectedBalanceMinor, after.LowestProjectedBalanceMinor, affected, explanation,
            ["This is a preview only. No payment, reservation or cash change is saved.",
             "The purchase is treated as an optional expense on the chosen date.",
             .. before.Assumptions]);
    }

    private static string Peso(long minor) => "₱" + (minor / 100m).ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
}
