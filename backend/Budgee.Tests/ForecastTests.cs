using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
namespace Budgee.Tests;

public sealed class ForecastTests
{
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
