using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
namespace Budgee.Tests;

// BG-63: loan end date and a different end-of-term payment.
public sealed class DebtEndOfTermTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static DateOnly First => Today.AddDays(5);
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
    private static async Task<List<JsonElement>> Dues(HttpClient client, Guid debt) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .Where(o => o.GetProperty("debtId").ValueKind == JsonValueKind.String && o.GetProperty("debtId").GetGuid() == debt
                && !o.GetProperty("isCancelled").GetBoolean())
            .OrderBy(o => o.GetProperty("dueOn").GetString()).ToList();
    private static async Task<bool> Protected(HttpClient client, string name) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={D(Today.AddDays(90))}"))
            .GetProperty("timeline").EnumerateArray().Any(l => l.GetProperty("name").GetString() == name);
    private static async Task<Guid> Loan(HttpClient client, bool replaces = true)
    {
        await Read(await Send(client, "/me", new { availableMinor = 5_000_000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        return (await Read(await Send(client, "/debts", new { name = "Car loan", balanceMinor = 1_000_000, minimumMinor = 100_000, annualRateBps = 1200,
            dueOn = D(First), type = "Loan", frequency = "Monthly", endsOn = D(First.AddMonths(2)), endFeeMinor = 300_000,
            endFeeLabel = "Balloon payment", endFeeReplacesLast = replaces }))).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task RegularDuesStopAtTheEndDateAndTheFeeIsScheduled()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client);
        var stored = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts")).EnumerateArray().Single();
        Assert.Equal(D(First.AddMonths(2)), stored.GetProperty("endsOn").GetString());
        Assert.Equal(300_000, stored.GetProperty("endFeeMinor").GetInt64());
        Assert.Equal("Balloon payment", stored.GetProperty("endFeeLabel").GetString());

        var dues = await Dues(client, debt);
        Assert.Equal([(D(First), 100_000L), (D(First.AddMonths(1)), 100_000L), (D(First.AddMonths(2)), 300_000L)],
            dues.Select(o => (o.GetProperty("dueOn").GetString(), o.GetProperty("amountMinor").GetInt64())));
        Assert.Equal("Car loan · Balloon payment", dues[^1].GetProperty("name").GetString());
        Assert.Equal("End of term", dues[^1].GetProperty("category").GetString());

        // The fee is protected in the plan and appears on its payday as a loan payment.
        Assert.True(await Protected(client, "Car loan · Balloon payment"));
        var plan = await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/paydays?horizonEnd={D(Today.AddDays(90))}");
        var line = plan.GetProperty("intervals").EnumerateArray().SelectMany(i => i.GetProperty("obligations").EnumerateArray())
            .Single(o => o.GetProperty("name").GetString() == "Car loan · Balloon payment");
        Assert.Equal("loans", line.GetProperty("type").GetString());

    }

    private sealed class Owner(Guid id) : Budgee.Application.Shared.ICurrentUser { public Guid Id => id; }

    [Fact]
    public async Task TheScheduledHorizonRunNeverAddsDuesPastTheEndDate()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        var debt = await Loan(client);
        await using (var db = fixture.RuntimeContext(owner))
        {
            var user = new Owner(owner);
            var service = new Budgee.Application.Planning.BudgetService(new Budgee.Infrastructure.Persistence.BudgetStore(db, user), user, TimeProvider.System);
            Assert.Equal(0, (await service.ExtendRecurringHorizon(CancellationToken.None)).DebtMinimumsAdded);
            await db.SaveChangesAsync();
        }
        Assert.Equal(3, (await Dues(client, debt)).Count);
    }

    [Fact]
    public async Task AClosingFeeIsAddedOnTopOfTheLastRegularPayment()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client, replaces: false);
        var dues = await Dues(client, debt);
        Assert.Equal(4, dues.Count);
        Assert.Equal(2, dues.Count(o => o.GetProperty("dueOn").GetString() == D(First.AddMonths(2))));
    }

    [Fact]
    public async Task PayingOffCancelsTheFeeAndAReversalRestoresIt()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client);
        var payment = await Read(await Send(client, $"/debts/{debt}/extra-payment", new { amountMinor = 1_000_000, principalMinor = 1_000_000, interestMinor = 0, feesMinor = 0 }));
        Assert.False(await Protected(client, "Car loan · Balloon payment"));
        await Read(await Send(client, $"/payments/{payment.GetProperty("id").GetGuid()}/reverse", new { reason = "Entered twice" }));
        Assert.True(await Protected(client, "Car loan · Balloon payment"));
    }

    [Fact]
    public async Task ChangingTheEndDateMovesTheFeeWithoutPhantomDues()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client);
        await Read(await Send(client, $"/debts/{debt}/future", new { minimumMinor = 100_000, dueOn = D(First), annualRateBps = 1200, type = "Loan",
            frequency = "Monthly", endsOn = D(First.AddMonths(3)), endFeeMinor = 250_000, endFeeLabel = "Final payment", endFeeReplacesLast = true }, HttpMethod.Put));
        var dues = await Dues(client, debt);
        Assert.Equal([(D(First), 100_000L), (D(First.AddMonths(1)), 100_000L), (D(First.AddMonths(2)), 100_000L), (D(First.AddMonths(3)), 250_000L)],
            dues.Select(o => (o.GetProperty("dueOn").GetString(), o.GetProperty("amountMinor").GetInt64())));
        Assert.Single(dues, o => o.GetProperty("category").GetString() == "End of term");

        // Removing the end date removes the fee and restores the regular schedule.
        await Read(await Send(client, $"/debts/{debt}/future", new { minimumMinor = 100_000, dueOn = D(First), annualRateBps = 1200, type = "Loan",
            frequency = "Monthly" }, HttpMethod.Put));
        dues = await Dues(client, debt);
        Assert.DoesNotContain(dues, o => o.GetProperty("category").GetString() == "End of term");
        Assert.True(dues.Count >= 12);
    }

    [Theory]
    [InlineData(-1, 300_000L, "INVALID_END_DATE")]
    [InlineData(null, 300_000L, "END_DATE_REQUIRED")]
    public async Task InvalidEndOfTermIsRejected(int? endOffsetDays, long fee, string code)
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Send(client, "/me", new { availableMinor = 0, bufferMinor = 0, plannedSavingsMinor = 0 }));
        using var response = await Send(client, "/debts", new { name = "Loan", balanceMinor = 1_000_000, minimumMinor = 100_000, dueOn = D(First),
            type = "Loan", frequency = "Monthly", endsOn = endOffsetDays is { } o ? D(First.AddDays(o)) : null, endFeeMinor = fee });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync());
    }
}
