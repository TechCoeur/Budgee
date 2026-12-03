using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
namespace Budgee.Tests;

public sealed class ForecastTests
{
    [Fact]
    public void SavingsNeverUsesLaterIncomeToCoverEarlierShortage()
    {
        var today = new DateOnly(2026, 10, 10);
        var bill = new Obligation { AmountMinor = 200_000, Kind = ObligationKind.EssentialExpense, DueOn = today };
        var payday = new IncomeEvent { AmountMinor = 500_000, ExpectedOn = today.AddDays(1) };
        var plan = Forecast.Calculate(new(100_000, 0, 0, today, today.AddDays(30), [payday], [bill]));
        Assert.Equal(100_000, Assert.Single(plan.Shortages).AmountMinor);
        Assert.Equal(0, plan.SuggestedSavingsMinor);
        Assert.Equal(400_000, plan.Timeline.Last().ProjectedBalanceMinor);
    }
    [Fact]
    public void SavingsIsBoundedByConfirmedCashAndLowestProtectedProjection()
    {
        var today = new DateOnly(2026, 10, 10);
        var bill = new Obligation { AmountMinor = 50_000, Kind = ObligationKind.EssentialExpense, DueOn = today.AddDays(1) };
        var payday = new IncomeEvent { AmountMinor = 900_000, ExpectedOn = today.AddDays(2) };
        var plan = Forecast.Calculate(new(100_000, 0, 0, today, today.AddDays(30), [payday], [bill]));
        Assert.Equal(50_000, plan.SafeToSpendMinor);
        Assert.Equal(50_000, plan.SuggestedSavingsMinor);
        Assert.Equal(50_000, plan.LowestProjectedBalanceMinor);
    }
    private static readonly DateOnly Today = new(2026, 10, 10);
    private static Obligation Item(long amount, ObligationKind kind = ObligationKind.EssentialExpense, int days = 1, long reserved = 0, long paid = 0) =>
        new() { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), AmountMinor = amount, Kind = kind, DueOn = Today.AddDays(days), ReservedMinor = reserved, PaidMinor = paid };
    private static ForecastInput Input(long cash, params Obligation[] items) => new(cash, 0, 0, Today, Today.AddDays(30), [], items);
    [Fact]
    public void BrdExampleHasSevenThousandPesosSafeToSpend()
    {
        var debt = Item(800_000, ObligationKind.DebtMinimum); debt.Id = Guid.NewGuid();
        var result = Forecast.Calculate(Input(3_000_000, Item(1_200_000), debt) with { BufferMinor = 200_000, PlannedSavingsMinor = 100_000 });
        Assert.Equal(700_000, result.SafeToSpendMinor);
    }
    [Fact]
    public void ExpectedIncomeNeverIncreasesCurrentSpendableMoney()
    {
        var income = new IncomeEvent { AmountMinor = 500_000, ExpectedOn = Today.AddDays(5) };
        var result = Forecast.Calculate(Input(100_000) with { Income = [income] });
        Assert.Equal(100_000, result.SafeToSpendMinor); Assert.Equal(600_000, result.Timeline.Last().ProjectedBalanceMinor);
        Assert.Equal(100_000, result.Timeline.Last().ConfirmedOnlyBalanceMinor);
    }
    [Fact]
    public void ReservationIsDeductedOnce()
    {
        var result = Forecast.Calculate(Input(300_000, Item(200_000, reserved: 150_000)));
        Assert.Equal(100_000, result.SafeToSpendMinor); Assert.Equal(100_000, result.Timeline.Last().ProjectedBalanceMinor);
        Assert.Equal(150_000, result.Breakdown.ReservedMinor); Assert.Equal(50_000, result.Breakdown.EssentialsMinor);
    }
    [Fact]
    public void LaterIncomeDoesNotHideAnEarlierShortage()
    {
        var result = Forecast.Calculate(Input(100_000, Item(200_000)) with { Income = [new() { AmountMinor = 500_000, ExpectedOn = Today.AddDays(5) }] });
        Assert.Single(result.Shortages); Assert.Equal(100_000, result.Shortages[0].AmountMinor);
        Assert.Equal(0, result.SafeToSpendMinor); Assert.Equal(0, result.SuggestedSavingsMinor);
        Assert.Equal(400_000, result.Timeline.Last().ProjectedBalanceMinor);
    }
    [Fact]
    public void SameDayExpectedPaydayDoesNotFundEarlierDuePayment()
    {
        var result = Forecast.Calculate(Input(0, Item(100)) with { Income = [new() { AmountMinor = 100, ExpectedOn = Today.AddDays(1) }] });
        Assert.Single(result.Shortages); Assert.Equal("ExpectedIncome", result.Timeline.Last().Kind);
    }
    [Fact]
    public void PaidItemsDoNotConsumeCashAgainAndOverdueItemsRemainDue()
    {
        var paid = Item(100, paid: 100); paid.Id = Guid.NewGuid();
        var result = Forecast.Calculate(Input(100, paid, Item(50, days: -1)));
        Assert.Single(result.Timeline); Assert.Equal(Today, result.Timeline[0].On); Assert.Equal(50, result.SafeToSpendMinor);
    }
    [Fact]
    public void ReservationsBeyondTheHorizonStillProtectCash()
    {
        var result = Forecast.Calculate(Input(1000, Item(700, days: 60, reserved: 500)));
        Assert.Equal(500, result.SafeToSpendMinor); Assert.Empty(result.Timeline);
    }
    [Fact]
    public void DuplicateObligationIsRejected()
    {
        var item = Item(100); Assert.Throws<RuleViolation>(() => Forecast.Calculate(Input(300, item, item)));
    }
    [Fact]
    public void SavingsCannotTakeProtectedCash()
    {
        var result = Forecast.Calculate(Input(100_000, Item(80_000)) with { BufferMinor = 10_000 });
        Assert.Equal(10_000, result.SuggestedSavingsMinor);
    }
    [Fact]
    public void PermutationsGiveTheSameOrderedForecast()
    {
        var debt = Item(20, ObligationKind.DebtMinimum); debt.Id = Guid.NewGuid(); var essential = Item(10);
        var a = Forecast.Calculate(Input(100, debt, essential)); var b = Forecast.Calculate(Input(100, essential, debt));
        Assert.Equal(a.Timeline, b.Timeline); Assert.Equal(70, a.SafeToSpendMinor);
    }
    [Fact]
    public void ExpectedIncomeFollowsEverySameDayObligationIncludingOptionalDebt()
    {
        var optional = Item(30, ObligationKind.DebtAdditional, days: 0);
        var essential = Item(20, days: 0); essential.Id = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var payday = new IncomeEvent { Id = Guid.Empty, AmountMinor = 100, ExpectedOn = Today };
        var result = Forecast.Calculate(Input(10, optional, essential) with { Income = [payday] });
        Assert.Equal(new[] { "EssentialExpense", "DebtAdditional", "ExpectedIncome" }, result.Timeline.Select(x => x.Kind));
        Assert.Equal(0, result.SafeToSpendMinor);
        Assert.Equal(2, result.Shortages.Count);
        Assert.Equal(10, result.Shortages[0].AmountMinor);
        Assert.Equal(40, result.Shortages[1].AmountMinor);
    }
    [Fact]
    public void ReorderingCanonicalInputsDoesNotChangeForecast()
    {
        var a = Item(50); var b = Item(20, ObligationKind.DebtMinimum); b.Id = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var first = new IncomeEvent { Id = Guid.Parse("44444444-4444-4444-4444-444444444444"), AmountMinor = 20, ExpectedOn = Today.AddDays(2) };
        var second = new IncomeEvent { Id = Guid.Parse("55555555-5555-5555-5555-555555555555"), AmountMinor = 30, ExpectedOn = Today.AddDays(2) };
        var x = Forecast.Calculate(Input(100, a, b) with { Income = [first, second] });
        var y = Forecast.Calculate(Input(100, b, a) with { Income = [second, first] });
        Assert.Equal(x.Timeline, y.Timeline);
        Assert.Equal(x.Shortages, y.Shortages);
        Assert.Equal(x.Breakdown, y.Breakdown);
        Assert.Equal(x.SafeToSpendMinor, y.SafeToSpendMinor);
        Assert.Null(x.CalculatedAt);
    }
    [Fact]
    public void FundingUsesConfirmedCashBeforeLaterPayday()
    {
        var essential = Item(300_000, days: 1);
        var minimum = Item(200_000, ObligationKind.DebtMinimum, days: 3);
        minimum.Id = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var payday = new IncomeEvent { Id = Guid.Parse("44444444-4444-4444-4444-444444444444"), AmountMinor = 200_000, ExpectedOn = Today.AddDays(2) };
        var plan = Forecast.Calculate(Input(400_000, minimum, essential) with { Income = [payday] });
        var funding = plan.Funding!;
        Assert.Equal(300_000, funding[0].ConfirmedMinor);
        Assert.Equal(100_000, funding[1].ConfirmedMinor);
        Assert.Equal(100_000, funding[1].ExpectedIncome.Single().AmountMinor);
        Assert.All(funding, x => Assert.Equal(0, x.ShortfallMinor));
        Assert.Equal(0, plan.SafeToSpendMinor);
    }
    [Fact]
    public void FutureEssentialRetainsPriorityOverEarlierOptionalOutflow()
    {
        var optional = Item(100, ObligationKind.OtherExpense, days: 1);
        var essential = Item(100, days: 3); essential.Id = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var plan = Forecast.Calculate(Input(100, optional, essential));
        var funded = plan.Funding!.Single(x => x.ObligationId == essential.Id);
        var atRisk = plan.Funding!.Single(x => x.ObligationId == optional.Id);
        Assert.Equal(100, funded.ConfirmedMinor);
        Assert.Equal(0, funded.ShortfallMinor);
        Assert.Equal(100, atRisk.ShortfallMinor);
    }
    [Fact]
    public void FundingShowsPartialShortfallAndNeverUsesIncomeAfterDueDate()
    {
        var due = Item(300_000, ObligationKind.DebtMinimum, days: 1);
        var later = new IncomeEvent { Id = Guid.NewGuid(), AmountMinor = 500_000, ExpectedOn = Today.AddDays(3) };
        var plan = Forecast.Calculate(Input(100_000, due) with { Income = [later] });
        var allocation = Assert.Single(plan.Funding!);
        Assert.Equal(100_000, allocation.ConfirmedMinor);
        Assert.Empty(allocation.ExpectedIncome);
        Assert.Equal(200_000, allocation.ShortfallMinor);
        Assert.Equal(0, due.PaidMinor);
    }
    [Fact]
    public void GeneratedDatasetsNeverSpendProtectedOrExpectedMoney()
    {
        var random = new Random(7);
        for (var n = 0; n < 100; n++)
        {
            long cash = random.Next(0, 100000), due = random.Next(1, 100000), reserve = random.Next(0, (int)due + 1);
            var result = Forecast.Calculate(Input(cash, Item(due, reserved: reserve)) with { Income = [new() { AmountMinor = 999999, ExpectedOn = Today.AddDays(20) }] });
            Assert.Equal(Math.Max(0, cash - due), result.SafeToSpendMinor);
        }
    }
}
