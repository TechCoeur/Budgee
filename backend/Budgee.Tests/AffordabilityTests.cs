using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
namespace Budgee.Tests;

// BG-37 "Can I afford this?" Gherkin scenarios and edge cases.
public sealed class AffordabilityTests
{
    private static readonly DateOnly Today = new(2026, 10, 10);
    private static Obligation Bill(long amount, int days, ObligationKind kind = ObligationKind.EssentialExpense, string name = "Rent") =>
        new() { Id = Guid.NewGuid(), Name = name, AmountMinor = amount, Kind = kind, DueOn = Today.AddDays(days) };
    private static ForecastInput Input(long cash, IReadOnlyList<IncomeEvent>? income = null, params Obligation[] items) =>
        new(cash, 0, 0, Today, Today.AddDays(30), income ?? [], items);

    [Fact]
    public void SafePurchaseExplainsRemainingSafeToSpend()
    {
        // BRD example: PHP 30,000 cash, 12,000 essential, 8,000 debt minimum, 2,000 buffer, 1,000 savings = PHP 7,000 safe.
        var input = Input(3_000_000, null, Bill(1_200_000, 3), Bill(800_000, 5, ObligationKind.DebtMinimum, "Loan"))
            with { BufferMinor = 200_000, PlannedSavingsMinor = 100_000 };
        var result = Affordability.Simulate(input, 100_000, Today);
        Assert.Equal(AffordabilityStatus.Safe, result.Status);
        Assert.Equal(700_000, result.SafeToSpendBeforeMinor);
        Assert.Equal(600_000, result.SafeToSpendAfterMinor);
        Assert.Equal(0, result.ProtectedFundsUsedMinor);
        Assert.Empty(result.Affected);
        Assert.Contains("₱6,000.00", result.Explanation[0]);
    }

    [Fact]
    public void PurchaseThatUnfundsBillBeforePaydayShowsBillDeficitAndDate()
    {
        var rent = Bill(80_000, 3);
        var payday = new IncomeEvent { Id = Guid.NewGuid(), Name = "Salary", AmountMinor = 500_000, ExpectedOn = Today.AddDays(5) };
        var result = Affordability.Simulate(Input(100_000, [payday], rent), 50_000, Today);
        Assert.Equal(AffordabilityStatus.AtRisk, result.Status);
        var hit = Assert.Single(result.Affected);
        Assert.Equal(rent.Id, hit.ObligationId);
        Assert.Equal("Rent", hit.Name);
        Assert.Equal(Today.AddDays(3), hit.On);
        Assert.Equal(30_000, hit.DeficitMinor);
        Assert.Equal(30_000, hit.AddedDeficitMinor);
        Assert.Equal(0, result.SafeToSpendAfterMinor);
        Assert.Contains(result.Explanation, e => e.Contains("Expected income later"));
    }

    [Fact]
    public void OnlyAddedDeficitIsBlamedOnThePurchase()
    {
        var rent = Bill(150_000, 3);
        var result = Affordability.Simulate(Input(100_000, null, rent), 20_000, Today.AddDays(1));
        var hit = Assert.Single(result.Affected);
        Assert.Equal(70_000, hit.DeficitMinor);
        Assert.Equal(20_000, hit.AddedDeficitMinor);
    }

    [Fact]
    public void PurchaseLargerThanCashIsItselfShort()
    {
        var result = Affordability.Simulate(Input(10_000), 25_000, Today);
        Assert.Equal(AffordabilityStatus.AtRisk, result.Status);
        var hit = Assert.Single(result.Affected);
        Assert.Equal(Affordability.HypotheticalId, hit.ObligationId);
        Assert.Equal(15_000, hit.AddedDeficitMinor);
    }

    [Fact]
    public void UsingBufferWithoutShortageIsConstrained()
    {
        var result = Affordability.Simulate(Input(100_000) with { BufferMinor = 50_000 }, 70_000, Today);
        Assert.Equal(AffordabilityStatus.Constrained, result.Status);
        Assert.Equal(50_000, result.SafeToSpendBeforeMinor);
        Assert.Equal(20_000, result.ProtectedFundsUsedMinor);
        Assert.Equal(0, result.SafeToSpendAfterMinor);
    }

    [Fact]
    public void SameDayBillsArePaidBeforeThePurchaseAndIncomeArrivesLast()
    {
        var rent = Bill(60_000, 2);
        var payday = new IncomeEvent { Id = Guid.NewGuid(), Name = "Salary", AmountMinor = 500_000, ExpectedOn = Today.AddDays(2) };
        var result = Affordability.Simulate(Input(100_000, [payday], rent), 50_000, Today.AddDays(2));
        var hit = Assert.Single(result.Affected);
        Assert.Equal(Affordability.HypotheticalId, hit.ObligationId);
        Assert.Equal(10_000, hit.AddedDeficitMinor);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(Rules.MaximumAmount + 1)]
    public void RejectsInvalidAmounts(long amount) =>
        Assert.Equal("INVALID_AMOUNT", Assert.Throws<RuleViolation>(() => Affordability.Simulate(Input(100_000), amount, Today)).Code);

    [Theory]
    [InlineData(-1)]
    [InlineData(31)]
    public void RejectsDatesOutsideThePlan(int days) =>
        Assert.Equal("INVALID_DATE", Assert.Throws<RuleViolation>(() => Affordability.Simulate(Input(100_000), 1_000, Today.AddDays(days))).Code);

    [Fact]
    public void SimulationDoesNotChangeTheInputRecords()
    {
        var rent = Bill(60_000, 2);
        var items = new List<Obligation> { rent };
        var input = new ForecastInput(100_000, 0, 0, Today, Today.AddDays(30), [], items);
        Affordability.Simulate(input, 90_000, Today);
        Assert.Single(items);
        Assert.Equal(0, rent.PaidMinor);
        Assert.Equal(0, rent.ReservedMinor);
    }
}

public sealed class AffordabilityApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static string Day(int days) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime).AddDays(days).ToString("yyyy-MM-dd");
    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task RepeatedSimulationsLeaveFinancialFactsUnchanged()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        (await Write(client, "/me", new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        (await Write(client, "/expenses", new { name = "Rent", amountMinor = 80_000, firstOn = Day(3), frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var counts = await fixture.ChangeRecordCounts(owner);
        var wallet = await client.GetStringAsync("/api/v1/me");
        var obligations = await client.GetStringAsync("/api/v1/obligations");

        JsonElement last = default;
        for (var i = 0; i < 3; i++)
        {
            using var response = await client.GetAsync($"/api/v1/simulations/affordability?amountMinor=50000&on={Day(0)}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            last = await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        var result = last.GetProperty("result");
        Assert.Equal("AtRisk", result.GetProperty("status").GetString());
        Assert.Equal("Rent", result.GetProperty("affected")[0].GetProperty("name").GetString());
        Assert.Equal(30_000, result.GetProperty("affected")[0].GetProperty("addedDeficitMinor").GetInt64());
        Assert.Equal("none", last.GetProperty("acceptedPlan").GetString());

        Assert.Equal(counts, await fixture.ChangeRecordCounts(owner));
        Assert.Equal(wallet, await client.GetStringAsync("/api/v1/me"));
        Assert.Equal(obligations, await client.GetStringAsync("/api/v1/obligations"));
    }

    [Fact]
    public async Task InvalidAmountIsRejected()
    {
        using var client = fixture.Client(Guid.NewGuid());
        (await Write(client, "/me", new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        using var response = await client.GetAsync("/api/v1/simulations/affordability?amountMinor=0");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SimulationIsRateLimitedPerUser()
    {
        using var client = fixture.Client(Guid.NewGuid());
        (await Write(client, "/me", new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 31; i++)
        {
            using var response = await client.GetAsync("/api/v1/simulations/affordability?amountMinor=1000");
            statuses.Add(response.StatusCode);
        }
        Assert.Equal(30, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
        using var other = fixture.Client(Guid.NewGuid());
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await other.GetAsync("/api/v1/simulations/affordability?amountMinor=1000")).StatusCode);
    }
}
