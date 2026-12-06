using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Domain.Planning;
namespace Budgee.Tests;

// BG-65: plan early or bulk payments and set money aside from paydays toward them.
public sealed class PlannedPaymentScheduleTests
{
    private static readonly DateOnly Today = new(2026, 12, 6);
    private static PlannedPayment Plan(long target, DateOnly on, SetAsideMode mode = SetAsideMode.Even, long? fixedMinor = null) =>
        new() { Id = Guid.NewGuid(), Name = "Pay loan", TargetMinor = target, TargetOn = on, StartOn = Today, Mode = mode, FixedMinor = fixedMinor };
    private static readonly DateOnly[] Paydays = [new(2026, 11, 30), new(2026, 12, 15), new(2026, 12, 31), new(2027, 1, 15), new(2027, 1, 31)];

    [Fact]
    public void EvenSplitCoversTodayAndEachPaydayBeforeTheTarget()
    {
        var schedule = PlannedPayments.Schedule(Plan(1_000_001, new(2027, 1, 15)), Paydays, Today);
        // The payday on the target date itself is too late to set money aside before paying.
        Assert.Equal([(Today, 333_334L), (new DateOnly(2026, 12, 15), 333_334L), (new DateOnly(2026, 12, 31), 333_333L)],
            schedule.Slots.Select(s => (s.On, s.AmountMinor)));
        Assert.Equal(333_334, schedule.AccumulatedMinor);
        Assert.Equal(666_667, schedule.RemainingMinor);
        Assert.False(schedule.FixedFallsShort);
    }

    [Fact]
    public void FixedAmountStopsAtTheTargetOrPutsTheRestOnTheLastPayday()
    {
        var enough = PlannedPayments.Schedule(Plan(500_000, new(2027, 2, 1), SetAsideMode.Fixed, 200_000), Paydays, Today);
        Assert.Equal([200_000L, 200_000L, 100_000L], enough.Slots.Select(s => s.AmountMinor));
        var shortOn = PlannedPayments.Schedule(Plan(500_000, new(2026, 12, 20), SetAsideMode.Fixed, 100_000), Paydays, Today);
        Assert.Equal([100_000L, 400_000L], shortOn.Slots.Select(s => s.AmountMinor));
        Assert.True(shortOn.FixedFallsShort);
    }

    [Fact]
    public void InterestSavedIsPositiveWhenTheRateAndMinimumAreKnown()
    {
        Assert.True(PlannedPayments.InterestSaved(5_000_000, 2400, 200_000, 2_000_000, 2) > 0);
        Assert.Null(PlannedPayments.InterestSaved(5_000_000, null, 200_000, 2_000_000, 2));
    }

    [Fact]
    public void SetAsidesAreGroupedOnTheirPaydayAndReduceTheRemainder()
    {
        var plan = Plan(300_000, new(2027, 1, 1));
        var income = new[] { new Budgee.Domain.Income.IncomeEvent { Id = Guid.NewGuid(), SourceId = Guid.NewGuid(), Name = "Salary", AmountMinor = 2_000_000, ExpectedOn = new(2026, 12, 15), IsPayday = true } };
        var slots = PlannedPayments.AsObligations(plan, PlannedPayments.Schedule(plan, [new DateOnly(2026, 12, 15)], Today)).ToList();
        var forecast = Forecast.Calculate(new(1_000_000, 0, 0, Today, new(2027, 1, 31), income, slots));
        Assert.Equal(300_000, forecast.Breakdown.SetAsideMinor);
        Assert.Equal(700_000, forecast.SafeToSpendMinor);
        Assert.Empty(forecast.Shortages);
        var view = PaydayPlan.Build(Today, new(2027, 1, 31), 1_000_000, income, slots, forecast.Funding!);
        var payday = Assert.Single(view.Intervals, i => i.StartsOn == new DateOnly(2026, 12, 15));
        Assert.Equal(150_000, payday.SetAsideMinor);
        Assert.Equal(150_000, payday.ToSetAsideMinor);
        Assert.Empty(payday.Obligations);
        Assert.Equal(2_000_000 - 150_000, payday.ProjectedRemainderMinor);
        Assert.Equal(150_000, Assert.Single(view.Intervals, i => i.IsCurrent).SetAsideMinor);
    }
}

public sealed class PlannedPaymentApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static string D(int days) => Today.AddDays(days).ToString("yyyy-MM-dd");
    private static async Task<HttpResponseMessage> Send(HttpClient client, string path, object body, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }
    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static async Task<JsonElement> Forecast(HttpClient client) => await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={D(90)}");
    private static async Task<long> Safe(HttpClient client) => (await Forecast(client)).GetProperty("safeToSpendMinor").GetInt64();
    private static async Task<(HttpClient Client, Guid Debt)> Setup(ApiFixture fixture)
    {
        var client = fixture.Client(Guid.NewGuid());
        await Read(await Send(client, "/me", new { availableMinor = 10_000_000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        await Read(await Send(client, "/income-sources", new { name = "Salary A", amountMinor = 2_000_000, firstOn = D(2), frequency = "Monthly" }));
        await Read(await Send(client, "/income-sources", new { name = "Salary B", amountMinor = 2_000_000, firstOn = D(17), frequency = "Monthly" }));
        var debt = (await Read(await Send(client, "/debts", new { name = "Car loan", balanceMinor = 5_000_000, minimumMinor = 100_000, annualRateBps = 1800,
            dueOn = D(25), type = "Loan", frequency = "Monthly" }))).GetProperty("id").GetGuid();
        return (client, debt);
    }

    [Fact]
    public async Task PlanSetAsideAndMakeTheBulkPaymentWithoutProtectingMoneyTwice()
    {
        var (client, debt) = await Setup(fixture);
        using var _ = client;
        var safeBefore = await Safe(client);
        var plan = (await Read(await Send(client, "/planned-payments", new { debtId = debt, targetMinor = 3_000_000, targetOn = D(40), mode = "Even" }))).GetProperty("id").GetGuid();

        var view = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/planned-payments")).EnumerateArray());
        Assert.Equal("Pay Car loan", view.GetProperty("name").GetString());
        var slots = view.GetProperty("slots").EnumerateArray().ToList();
        Assert.Equal(3_000_000, slots.Sum(s => s.GetProperty("amountMinor").GetInt64()));
        Assert.Equal(D(0), slots[0].GetProperty("on").GetString());
        Assert.Equal(slots[0].GetProperty("amountMinor").GetInt64(), view.GetProperty("accumulatedMinor").GetInt64());
        Assert.True(view.GetProperty("interestSavedMinor").GetInt64() > 0);

        // Each payday shows its set-aside, and safe-to-spend drops by the whole target once.
        Assert.Equal(safeBefore - 3_000_000, await Safe(client));
        Assert.Equal(3_000_000, (await Forecast(client)).GetProperty("breakdown").GetProperty("setAsideMinor").GetInt64());
        var intervals = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/paydays?horizonEnd={D(90)}")).GetProperty("intervals").EnumerateArray().ToList();
        foreach (var slot in slots.Skip(1))
        {
            var interval = intervals.Single(i => i.GetProperty("startsOn").GetString() == slot.GetProperty("on").GetString());
            Assert.Equal(slot.GetProperty("amountMinor").GetInt64(), interval.GetProperty("setAsideMinor").GetInt64());
            Assert.Equal("Pay Car loan", Assert.Single(interval.GetProperty("setAsides").EnumerateArray()).GetProperty("name").GetString());
        }
        Assert.Equal(3_000_000, intervals.Sum(i => i.GetProperty("setAsideMinor").GetInt64()));

        // Recording the payment lowers the balance and releases the set-aside.
        await Read(await Send(client, $"/planned-payments/{plan}/complete", new { principalMinor = 3_000_000, interestMinor = 0, feesMinor = 0 }));
        var stored = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts")).EnumerateArray().Single();
        Assert.Equal(2_000_000, stored.GetProperty("balanceMinor").GetInt64());
        Assert.Equal(0, (await Forecast(client)).GetProperty("breakdown").GetProperty("setAsideMinor").GetInt64());
        Assert.Equal(safeBefore - 3_000_000, await Safe(client));
        view = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/planned-payments")).EnumerateArray());
        Assert.Equal("Completed", view.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.String, view.GetProperty("paymentId").ValueKind);
        using var again = await Send(client, $"/planned-payments/{plan}/complete", new { principalMinor = 3_000_000, interestMinor = 0, feesMinor = 0 });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task CancellingReturnsTheSetAsideToSafeToSpend()
    {
        var (client, debt) = await Setup(fixture);
        using var _ = client;
        var safeBefore = await Safe(client);
        var plan = (await Read(await Send(client, "/planned-payments", new { debtId = debt, targetMinor = 1_000_000, targetOn = D(30), mode = "Fixed", fixedMinor = 400_000 }))).GetProperty("id").GetGuid();
        Assert.Equal(safeBefore - 1_000_000, await Safe(client));
        await Read(await Send(client, $"/planned-payments/{plan}", new { name = "Early payoff", debtId = debt, targetMinor = 1_500_000, targetOn = D(30), mode = "Even" }, HttpMethod.Put));
        Assert.Equal(safeBefore - 1_500_000, await Safe(client));
        await Read(await Send(client, $"/planned-payments/{plan}/cancel", new { }));
        Assert.Equal(safeBefore, await Safe(client));
        Assert.Equal("Cancelled", Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/planned-payments")).EnumerateArray()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task ABillCoveredByAPlanIsProtectedOnce()
    {
        var (client, _) = await Setup(fixture);
        using var c = client;
        await Read(await Send(client, "/bills", new { name = "Tuition", category = "School", amountMinor = 1_200_000, firstOn = D(60), frequency = "Once" }));
        var bill = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/bills")).EnumerateArray());
        var safeBefore = await Safe(client);
        var plan = (await Read(await Send(client, "/planned-payments", new { obligationId = bill.GetProperty("nextId").GetGuid(), targetMinor = 1_200_000, targetOn = D(45) }))).GetProperty("id").GetGuid();
        Assert.Equal(safeBefore, await Safe(client));
        var breakdown = (await Forecast(client)).GetProperty("breakdown");
        Assert.Equal(1_200_000, breakdown.GetProperty("setAsideMinor").GetInt64());
        await Read(await Send(client, $"/planned-payments/{plan}/complete", new { }));
        Assert.Equal(0, (await Forecast(client)).GetProperty("breakdown").GetProperty("setAsideMinor").GetInt64());
        Assert.Equal(safeBefore, await Safe(client));
    }

    [Fact]
    public async Task APlanCannotExceedTheBalance()
    {
        var (client, debt) = await Setup(fixture);
        using var _ = client;
        using var response = await Send(client, "/planned-payments", new { debtId = debt, targetMinor = 6_000_000, targetOn = D(30) });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
