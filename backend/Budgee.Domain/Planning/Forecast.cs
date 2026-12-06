using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
namespace Budgee.Domain.Planning;

public sealed record ForecastInput(long AvailableMinor, long BufferMinor, long PlannedSavingsMinor,
    DateOnly Today, DateOnly HorizonEnd, IReadOnlyList<IncomeEvent> Income, IReadOnlyList<Obligation> Obligations);
public sealed record ForecastLine(Guid Id, string Name, DateOnly On, string Kind, long AmountMinor,
    long ProjectedBalanceMinor, long ConfirmedOnlyBalanceMinor, long ReservedMinor, Guid? DebtId);
public sealed record Shortage(Guid ObligationId, DateOnly On, long AmountMinor);
public sealed record FundingSource(Guid IncomeId, long AmountMinor);
public sealed record FundingAllocation(Guid ObligationId, DateOnly DueOn, long ReservedMinor,
    long ConfirmedMinor, IReadOnlyList<FundingSource> ExpectedIncome, long ShortfallMinor);
public sealed record ForecastBreakdown(long ReservedMinor, long EssentialsMinor, long DebtMinimumsMinor,
    long OtherExpensesMinor, long BufferMinor, long PlannedSavingsMinor, long SetAsideMinor = 0);
public sealed record ForecastResult(string Currency, DateOnly AsOf, DateOnly HorizonEnd,
    long ConfirmedAvailableMinor, long SafeToSpendMinor, long LowestProjectedBalanceMinor,
    long SuggestedSavingsMinor, ForecastBreakdown Breakdown, IReadOnlyList<ForecastLine> Timeline,
    IReadOnlyList<Shortage> Shortages, IReadOnlyList<string> Assumptions, DateTimeOffset? CalculatedAt = null,
    IReadOnlyList<FundingAllocation>? Funding = null);

public static class Forecast
{
    public static ForecastResult Calculate(ForecastInput input)
    {
        Rules.Ledger(input.AvailableMinor);
        Rules.Money(input.BufferMinor); Rules.Money(input.PlannedSavingsMinor);
        Rules.Require(input.HorizonEnd >= input.Today && input.HorizonEnd <= input.Today.AddDays(90), "INVALID_HORIZON", "Choose a forecast horizon of up to 90 days.");
        var outstanding = input.Obligations.Where(o => o.RemainingMinor > 0).ToList();
        var obligations = outstanding.Where(o => o.DueOn <= input.HorizonEnd).ToList();
        Rules.Require(outstanding.Select(o => o.Id).Distinct().Count() == outstanding.Count, "DUPLICATE_OBLIGATION", "An obligation can appear only once.");
        foreach (var o in outstanding)
        {
            Rules.Money(o.AmountMinor, true);
            Rules.Require(o.PaidMinor >= 0 && o.PaidMinor <= o.AmountMinor && o.ReservedMinor >= 0 && o.ReservedMinor <= o.RemainingMinor,
                "INVALID_OBLIGATION", "Payments and reservations must fit the obligation.");
        }
        var income = input.Income.Where(i => i.ConfirmedAt == null && i.ExpectedOn >= input.Today && i.ExpectedOn <= input.HorizonEnd).ToList();
        foreach (var i in income) Rules.Money(i.AmountMinor, true);
        Rules.Require(income.Select(i => i.Id).Distinct().Count() == income.Count, "DUPLICATE_INCOME", "Income can appear only once.");
        var reserved = outstanding.Sum(o => o.ReservedMinor);
        long Unreserved(ObligationKind kind) => obligations.Where(o => o.Kind == kind).Sum(o => o.RemainingMinor - o.ReservedMinor);
        var essentials = Unreserved(ObligationKind.EssentialExpense);
        var debt = Unreserved(ObligationKind.DebtMinimum);
        var other = checked(Unreserved(ObligationKind.OtherExpense) + Unreserved(ObligationKind.DebtAdditional));
        // BG-65: set-asides for planned payments due in this horizon, including those already accumulated.
        var setAside = Unreserved(ObligationKind.SetAside);
        var protectedTotal = checked(reserved + essentials + debt + other + setAside + input.BufferMinor + input.PlannedSavingsMinor);
        // Conservative: protect every planned obligation in this horizon. Expected money is never spendable today.
        var safe = Math.Max(0, checked(input.AvailableMinor - protectedTotal));
        var projected = input.AvailableMinor;
        var confirmed = projected;
        var lowest = projected;
        var timeline = new List<ForecastLine>();
        var shortages = new List<Shortage>();
        if (input.AvailableMinor < 0)
            shortages.Add(new(Guid.Empty, input.Today, -input.AvailableMinor));
        var events = obligations.Select(o => new
        {
            o.Id,
            o.Name,
            On = o.DueOn < input.Today ? input.Today : o.DueOn,
            // Set-asides come from the day's income, so they follow it.
            Rank = o.Kind == ObligationKind.SetAside ? 5 : (int)o.Kind,
            Amount = -o.RemainingMinor,
            Reserved = o.ReservedMinor,
            o.DebtId,
            Kind = o.Kind.ToString()
        })
            .Concat(income.Select(i => new { i.Id, i.Name, On = i.ExpectedOn, Rank = 4, Amount = i.AmountMinor, Reserved = 0L, DebtId = (Guid?)null, Kind = "ExpectedIncome" }))
            .OrderBy(e => e.On).ThenBy(e => e.Rank).ThenBy(e => e.Id);
        foreach (var e in events)
        {
            projected = checked(projected + e.Amount);
            if (e.Amount < 0)
            {
                confirmed = checked(confirmed + e.Amount);
                if (projected < 0) shortages.Add(new(e.Id, e.On, -projected));
            }
            lowest = Math.Min(lowest, projected);
            timeline.Add(new(e.Id, e.Name, e.On, e.Kind, e.Amount, projected, confirmed, e.Reserved, e.DebtId));
        }
        // Funding suggestions are virtual. A reservation is already part of its obligation,
        // and expected income is only eligible after its calendar date's obligations.
        var reservedPool = outstanding.Sum(o => o.ReservedMinor);
        var confirmedPool = Math.Max(0, checked(input.AvailableMinor - reservedPool));
        var expectedPool = income.OrderBy(i => i.ExpectedOn).ThenBy(i => i.Id)
            .Select(i => new { i.Id, i.ExpectedOn, Remaining = i.AmountMinor }).ToList();
        var funding = new List<FundingAllocation>();
        // Protect essentials and required minimums before optional outflows. Within
        // each priority, earlier deadlines and then stable IDs take precedence.
        foreach (var item in obligations.OrderBy(o => (int)o.Kind).ThenBy(o => o.DueOn).ThenBy(o => o.Id))
        {
            var need = item.RemainingMinor - item.ReservedMinor;
            var confirmedPart = Math.Min(need, confirmedPool);
            confirmedPool -= confirmedPart; need -= confirmedPart;
            var sources = new List<FundingSource>();
            var due = item.DueOn < input.Today ? input.Today : item.DueOn;
            for (var index = 0; index < expectedPool.Count && need > 0; index++)
            {
                var source = expectedPool[index];
                // A set-aside on a payday is taken from that day's income; a due cannot wait for it.
                var eligible = item.Kind == ObligationKind.SetAside ? source.ExpectedOn <= due : source.ExpectedOn < due;
                if (!eligible || source.Remaining == 0) continue;
                var used = Math.Min(need, source.Remaining);
                sources.Add(new(source.Id, used)); need -= used;
                expectedPool[index] = new { source.Id, source.ExpectedOn, Remaining = source.Remaining - used };
            }
            funding.Add(new(item.Id, item.DueOn, item.ReservedMinor, confirmedPart, sources, need));
        }
        funding = funding.OrderBy(x => x.DueOn).ThenBy(x => x.ObligationId).ToList();
        // Do not recommend extra savings if any due-date shortage occurs or protected funds are needed.
        var savings = shortages.Count > 0 ? 0 : Math.Min(safe, Math.Max(0, lowest - input.BufferMinor - input.PlannedSavingsMinor));
        return new("PHP", input.Today, input.HorizonEnd, input.AvailableMinor, safe, lowest, savings,
            new(reserved, essentials, debt, other, input.BufferMinor, input.PlannedSavingsMinor, setAside), timeline, shortages,
            ["Expected income is projected, never confirmed cash.", "Same-day obligations precede expected income.",
             "Reservations earmark an obligation and are not a second cash outflow.", "Overdue unpaid obligations are considered due today.",
             "Safe-to-spend protects all obligations in this horizon; projections are estimates."],
            Funding: funding);
    }
}
