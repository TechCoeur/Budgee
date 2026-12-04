using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
namespace Budgee.Tests;

// BG-36 snowball/avalanche guidance. Amortization fixtures are computed independently below.
public sealed class DebtStrategyTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);
    private static readonly DebtSafety Funded = new(500_000, 0, Today.AddDays(90));
    private static DebtTerms Debt(string name, long balance, int? bps, long minimum = 100_000, Frequency frequency = Frequency.Monthly) =>
        new(Guid.NewGuid(), name, balance, minimum, bps, frequency);

    [Fact]
    public void SnowballThenAvalancheFollowBalanceThenRate()
    {
        var card = Debt("Card", 2_000_000, 3600);
        var loan = Debt("Loan", 500_000, 1200);
        Assert.Equal(["Loan", "Card"], DebtStrategy.Plan([card, loan], DebtStrategyKind.Snowball, 0, Funded, Today).Debts.Select(d => d.Name));
        var avalanche = DebtStrategy.Plan([card, loan], DebtStrategyKind.Avalanche, 0, Funded, Today);
        Assert.Equal(["Card", "Loan"], avalanche.Debts.Select(d => d.Name));
        Assert.Equal(card.Id, avalanche.TargetDebtId);
    }

    [Fact]
    public void TiesAreDeterministic()
    {
        var b = Debt("B", 100_000, 1000); var a = Debt("A", 100_000, 1000);
        Assert.Equal(["A", "B"], DebtStrategy.Order([b, a], DebtStrategyKind.Snowball).Select(d => d.Name));
        Assert.Equal(["A", "B"], DebtStrategy.Order([b, a], DebtStrategyKind.Avalanche).Select(d => d.Name));
        var higherRate = Debt("Z", 100_000, 2000);
        Assert.Equal("Z", DebtStrategy.Order([a, higherRate], DebtStrategyKind.Snowball)[0].Name);
    }

    [Fact]
    public void AvalanchePutsUnknownRatesLast()
    {
        var unknown = Debt("Family", 50_000, null); var known = Debt("Card", 900_000, 100);
        Assert.Equal(["Card", "Family"], DebtStrategy.Order([unknown, known], DebtStrategyKind.Avalanche).Select(d => d.Name));
    }

    [Fact]
    public void ShortageSuppressesExtraRepayment()
    {
        var result = DebtStrategy.Plan([Debt("Loan", 500_000, 1200)], DebtStrategyKind.Snowball, 0,
            new(400_000, 1, Today.AddDays(90)), Today);
        Assert.Equal(0, result.SuggestedExtraNowMinor);
        Assert.Contains("not fully funded", result.SafetyReason);
    }

    [Fact]
    public void ExtraIsCappedBySafeToSpendAndTargetBalance()
    {
        Assert.Equal(300_000, DebtStrategy.Plan([Debt("Loan", 300_000, 0)], DebtStrategyKind.Snowball, 0, Funded, Today).SuggestedExtraNowMinor);
        Assert.Equal(0, DebtStrategy.Plan([Debt("Loan", 300_000, 0)], DebtStrategyKind.Snowball, 0, new(0, 0, Today), Today).SuggestedExtraNowMinor);
    }

    [Fact]
    public void UnknownRateOrScheduleBlocksPayoffDatesInsteadOfGuessing()
    {
        var result = DebtStrategy.Plan([Debt("Family", 100_000, null), Debt("Store", 50_000, 0, 10_000, Frequency.Once)],
            DebtStrategyKind.Snowball, 0, Funded, Today);
        Assert.False(result.ProjectionAvailable);
        Assert.Null(result.DebtFreeMonth);
        Assert.All(result.Debts, d => Assert.Null(d.PayoffMonth));
        Assert.Contains(result.Debts, d => d.Missing.Contains("Interest rate is unknown."));
        Assert.Contains(result.Debts, d => d.Missing.Any(m => m.Contains("one-off")));
    }

    [Fact]
    public void ZeroRateAmortizesExactly()
    {
        var result = DebtStrategy.Plan([Debt("Loan", 1_000_000, 0, 300_000)], DebtStrategyKind.Snowball, 0, Funded, Today);
        Assert.True(result.ProjectionAvailable);
        Assert.Equal(4, result.DebtFreeMonths); // 3 x 3,000 then 1,000
        Assert.Equal("2027-04", result.DebtFreeMonth);
        Assert.Equal(0, result.TotalInterestMinor);
    }

    [Fact]
    public void InterestMatchesIndependentAmortization()
    {
        // ₱10,000 at 12%/yr (1%/month), ₱2,000 monthly: hand-computed schedule.
        long balance = 1_000_000, interest = 0; var months = 0;
        while (balance > 0)
        {
            var charge = (long)Math.Round(balance * 0.01m, MidpointRounding.AwayFromZero);
            interest += charge; balance += charge; balance -= Math.Min(balance, 200_000); months++;
        }
        var result = DebtStrategy.Plan([Debt("Loan", 1_000_000, 1200, 200_000)], DebtStrategyKind.Avalanche, 0, Funded, Today);
        Assert.Equal(months, result.DebtFreeMonths);
        Assert.Equal(interest, result.TotalInterestMinor);
        Assert.Equal(6, months);
        Assert.Equal(31_117, interest); // 100 + 81 + 61.81 + 42.43 + 22.85 + 3.08 pesos
    }

    [Fact]
    public void FreedMinimumsAndExtraRollToNextDebt()
    {
        var small = Debt("Small", 100_000, 0, 100_000);
        var big = Debt("Big", 1_000_000, 0, 100_000);
        var plain = DebtStrategy.Plan([small, big], DebtStrategyKind.Snowball, 0, Funded, Today);
        // Month 1 clears Small; from month 2 Big gets ₱2,000 a month: 1,000 + 2,000*4 + 1,000 → month 6.
        Assert.Equal(1, plain.Debts[0].PayoffMonths);
        Assert.Equal(6, plain.Debts[1].PayoffMonths);
        var extra = DebtStrategy.Plan([small, big], DebtStrategyKind.Snowball, 100_000, Funded, Today);
        Assert.True(extra.DebtFreeMonths < plain.DebtFreeMonths);
    }

    [Fact]
    public void AvalancheCostsNoMoreInterestThanSnowball()
    {
        var debts = new[] { Debt("Card", 3_000_000, 3600, 150_000), Debt("Loan", 800_000, 600, 50_000) };
        var snow = DebtStrategy.Plan(debts, DebtStrategyKind.Snowball, 200_000, Funded, Today);
        var aval = DebtStrategy.Plan(debts, DebtStrategyKind.Avalanche, 200_000, Funded, Today);
        Assert.True(aval.TotalInterestMinor <= snow.TotalInterestMinor);
    }

    [Fact]
    public void MinimumBelowInterestIsFlagged()
    {
        var result = DebtStrategy.Plan([Debt("Card", 10_000_000, 3600, 100_000)], DebtStrategyKind.Avalanche, 0, Funded, Today);
        Assert.False(result.ProjectionAvailable);
        Assert.Contains(result.Debts[0].Missing, m => m.Contains("may not cover interest"));
    }

    [Fact]
    public void RecurringMinimumsAreAveragedPerMonth()
    {
        Assert.Equal(43_333, DebtStrategy.MonthlyMinimum(Debt("W", 1, 0, 10_000, Frequency.Weekly)));
        Assert.Equal(21_667, DebtStrategy.MonthlyMinimum(Debt("B", 1, 0, 10_000, Frequency.Biweekly)));
        Assert.Equal(20_000, DebtStrategy.MonthlyMinimum(Debt("S", 1, 0, 10_000, Frequency.Semimonthly)));
    }

    [Fact]
    public void SameInputsGiveSameResult()
    {
        var debts = new[] { Debt("Card", 3_000_000, 3600, 150_000), Debt("Loan", 800_000, 600, 50_000) };
        var a = DebtStrategy.Plan(debts, DebtStrategyKind.Avalanche, 10_000, Funded, Today);
        var b = DebtStrategy.Plan(debts.Reverse().ToArray(), DebtStrategyKind.Avalanche, 10_000, Funded, Today);
        Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(b));
    }

    [Fact]
    public void RejectsNegativeExtra() =>
        Assert.Equal("INVALID_AMOUNT", Assert.Throws<RuleViolation>(() => DebtStrategy.Plan([], DebtStrategyKind.Snowball, -1, Funded, Today)).Code);
}

public sealed class DebtStrategyApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static string Day(int days) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime).AddDays(days).ToString("yyyy-MM-dd");
    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task StrategyIsReadOnlyAndProtectsMinimums()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        (await Write(client, "/me", new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        (await Write(client, "/debts", new { name = "Card", balanceMinor = 2_000_000, minimumMinor = 50_000, annualRateBps = 3600, dueOn = Day(5), type = "CreditCard", frequency = "Monthly" })).EnsureSuccessStatusCode();
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 500_000, minimumMinor = 20_000, annualRateBps = 1200, dueOn = Day(6), type = "Loan", frequency = "Monthly" })).EnsureSuccessStatusCode();
        var counts = await fixture.ChangeRecordCounts(owner);

        var snowball = await client.GetFromJsonAsync<JsonElement>("/api/v1/debts/strategy?strategy=Snowball");
        var avalanche = await client.GetFromJsonAsync<JsonElement>("/api/v1/debts/strategy?strategy=Avalanche&monthlyExtraMinor=10000");
        Assert.Equal("Loan", snowball.GetProperty("debts")[0].GetProperty("name").GetString());
        Assert.Equal("Card", avalanche.GetProperty("debts")[0].GetProperty("name").GetString());
        Assert.True(avalanche.GetProperty("projectionAvailable").GetBoolean());
        // Minimums due in the next 90 days (₱700 a month) exceed ₱1,000 cash, so no extra is suggested.
        Assert.Equal(0, snowball.GetProperty("suggestedExtraNowMinor").GetInt64());
        Assert.Equal(counts, await fixture.ChangeRecordCounts(owner));
    }

    [Fact]
    public async Task FundedPlanSuggestsExtraForTarget()
    {
        using var client = fixture.Client(Guid.NewGuid());
        (await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 100_000, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 500_000, minimumMinor = 20_000, annualRateBps = 1200, dueOn = Day(5), type = "Loan", frequency = "Monthly" })).EnsureSuccessStatusCode();
        var result = await client.GetFromJsonAsync<JsonElement>("/api/v1/debts/strategy");
        var safe = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={Day(90)}")).GetProperty("safeToSpendMinor").GetInt64();
        Assert.Equal(Math.Min(safe, 500_000), result.GetProperty("suggestedExtraNowMinor").GetInt64());
        Assert.True(result.GetProperty("suggestedExtraNowMinor").GetInt64() > 0);
        Assert.Equal("Snowball", result.GetProperty("strategy").GetString());
    }
}
