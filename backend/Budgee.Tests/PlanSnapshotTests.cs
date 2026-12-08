using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Application.Planning;
using Budgee.Application.Shared;
using Budgee.Infrastructure.Persistence;
namespace Budgee.Tests;

// Home and By payday read their records in one round trip (BudgetStore.PlanSnapshot). The result
// must match the tracked, one-query-per-type path that writes still use, record for record.
public sealed class PlanSnapshotTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private sealed class Tenant(Guid id) : ICurrentUser { public Guid Id => id; }

    private static async Task<JsonElement> Post(HttpClient c, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await c.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {text}");
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task OneTripPlanMatchesTheTrackedPlan()
    {
        var user = Guid.NewGuid();
        using var c = fixture.Client(user);
        var t = Today;
        var mid = new DateOnly(t.Year, t.Month, 15);
        var payday = mid > t ? mid : new DateOnly(t.Year, t.Month, DateTime.DaysInMonth(t.Year, t.Month));
        if (payday <= t) payday = new DateOnly(t.Year, t.Month, 1).AddMonths(1).AddDays(14);
        await Post(c, "/me", new { availableMinor = 3_000_000, bufferMinor = 50_000, plannedSavingsMinor = 10_000 });
        await Post(c, "/income-sources", new { name = "Salary", amountMinor = 2_500_000, firstOn = D(payday), frequency = "Semimonthly", isPayday = true });
        await Post(c, "/income-sources", new { name = "Side gig", amountMinor = 40_000, firstOn = D(t.AddDays(2)), frequency = "Once", isPayday = false });
        var rent = await Post(c, "/expenses", new { name = "Rent", amountMinor = 300_000, firstOn = D(t.AddDays(1)), frequency = "Monthly", essential = true, category = "Housing" });
        await Post(c, "/expenses", new { name = "Food", amountMinor = 20_000, firstOn = D(t), frequency = "Weekly", essential = true, category = "Food" });
        var rentDue = (await c.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .Where(o => o.GetProperty("name").GetString() == "Rent").OrderBy(o => o.GetProperty("dueOn").GetString()).First();
        await Post(c, $"/obligations/{rentDue.GetProperty("id").GetGuid()}/pay", new { amountMinor = 100_000, actualOn = D(t) }); // part-paid
        var card = await Post(c, "/cards", new { name = "Visa", institution = "Bank", kind = "Credit", period = "StatementCycle",
            cutoffDay = 28, dueDay = 10, capMinor = 1_000_000, warningPercent = 80, creditLimitMinor = 5_000_000 });
        await Post(c, $"/cards/{card.GetProperty("id").GetGuid()}/entries", new { kind = "Purchase", amountMinor = 120_000, actualOn = D(t), merchant = "Phone shop",
            paymentPlan = "Installments", installmentMonths = 3 });
        var loan = await Post(c, "/debts", new { name = "Loan", balanceMinor = 2_000_000, minimumMinor = 50_000, annualRateBps = 1200,
            dueOn = D(t.AddDays(5)), type = "Loan", frequency = "Monthly" });
        await Post(c, "/planned-payments", new { debtId = loan.GetProperty("id").GetGuid(), targetMinor = 600_000, targetOn = D(t.AddDays(40)), mode = "Even" });
        await Post(c, "/bills", new { name = "Tuition", category = "School", amountMinor = 900_000, firstOn = D(t.AddDays(60)), frequency = "Once" });
        var bill = (await c.GetFromJsonAsync<JsonElement>("/api/v1/bills")).EnumerateArray().Single(b => b.GetProperty("name").GetString() == "Tuition");
        await Post(c, "/planned-payments", new { obligationId = bill.GetProperty("nextId").GetGuid(), targetMinor = 900_000, targetOn = D(t.AddDays(45)) });
        await Post(c, "/savings-goals", new { name = "Emergency fund", targetMinor = 500_000, targetOn = D(t.AddDays(180)), plannedMinor = 20_000 });

        await using var db = fixture.RuntimeContext(user);
        var tenant = new Tenant(user);
        var service = new BudgetService(new BudgetStore(db, tenant), tenant, TimeProvider.System);
        foreach (var days in new[] { 7, 30, 90 })
        {
            var end = service.Today.AddDays(days);
            Assert.Equal(Comparable(await service.Forecast(end, default)), Comparable(await service.ForecastReadOnly(end, default)));
            Assert.Equal(Comparable(await service.PaydayPlan(end, default)), Comparable(await service.PaydayPlan(end, default, readOnly: true)));
        }
    }

    // Everything except the calculation time.
    private static string Comparable<T>(T result)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(result))!.AsObject();
        node.Remove("CalculatedAt");
        return node.ToJsonString();
    }
}
