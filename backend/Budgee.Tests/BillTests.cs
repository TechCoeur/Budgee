using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
namespace Budgee.Tests;

// BG-62: bills and obligations are protected like other dues but are never debts.
public sealed class BillTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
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
    private static async Task<HttpClient> Setup(ApiFixture fixture, long cash = 1_000_000)
    {
        var client = fixture.Client(Guid.NewGuid());
        await Read(await Send(client, "/me", new { availableMinor = cash, bufferMinor = 0, plannedSavingsMinor = 0 }));
        return client;
    }

    [Fact]
    public async Task AMonthlyUtilityBillIsProtectedOnItsPaydayAndReducesSafeToSpend()
    {
        using var client = await Setup(fixture);
        await Read(await Send(client, "/income-sources", new { name = "Salary", amountMinor = 2_000_000, firstOn = D(Today.AddDays(1)), frequency = "Monthly" }));
        var before = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={D(Today.AddDays(30))}")).GetProperty("safeToSpendMinor").GetInt64();
        await Read(await Send(client, "/bills", new { name = "Electricity", category = "utilities", amountMinor = 250_000, firstOn = D(Today.AddDays(10)), frequency = "Monthly", isVariable = true }));

        var bill = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/bills")).EnumerateArray());
        Assert.Equal("Utilities", bill.GetProperty("category").GetString());
        Assert.Equal("Monthly", bill.GetProperty("frequency").GetString());
        Assert.Equal(D(Today.AddDays(10)), bill.GetProperty("nextDueOn").GetString());
        Assert.True(bill.GetProperty("isVariable").GetBoolean());

        var after = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={D(Today.AddDays(30))}")).GetProperty("safeToSpendMinor").GetInt64();
        Assert.Equal(before - 250_000, after);
        var interval = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/paydays?horizonEnd={D(Today.AddDays(30))}"))
            .GetProperty("intervals").EnumerateArray().Single(i => i.GetProperty("startsOn").GetString() == D(Today.AddDays(1)));
        var line = Assert.Single(interval.GetProperty("obligations").EnumerateArray());
        Assert.Equal("bills", line.GetProperty("type").GetString());
        Assert.Equal("Electricity", line.GetProperty("name").GetString());
    }

    [Fact]
    public async Task MarkingABillPaidMeansItIsNoLongerProtectedTwice()
    {
        using var client = await Setup(fixture);
        await Read(await Send(client, "/bills", new { name = "Internet", category = "Internet and phone", amountMinor = 150_000, firstOn = D(Today.AddDays(3)), frequency = "Monthly" }));
        var bill = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/bills")).EnumerateArray());
        var safeBefore = (await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={D(Today.AddDays(20))}")).GetProperty("safeToSpendMinor").GetInt64();
        await Read(await Send(client, $"/obligations/{bill.GetProperty("nextId").GetGuid()}/pay", new { amountMinor = 150_000 }));

        var plan = await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={D(Today.AddDays(20))}");
        // Cash dropped by the payment and the bill is no longer protected, so safe-to-spend is unchanged.
        Assert.Equal(safeBefore, plan.GetProperty("safeToSpendMinor").GetInt64());
        Assert.Equal(850_000, plan.GetProperty("confirmedAvailableMinor").GetInt64());
        bill = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/bills")).EnumerateArray());
        Assert.Equal(D(Today.AddDays(3)), bill.GetProperty("lastPaidOn").GetString());
        Assert.Equal(D(Today.AddDays(3).AddMonths(1)), bill.GetProperty("nextDueOn").GetString());
    }

    [Fact]
    public async Task ABillIsNotADebtAndCanBeChangedOrCancelled()
    {
        using var client = await Setup(fixture);
        await Read(await Send(client, "/bills", new { name = "Tuition", category = "School", amountMinor = 1_000_000, firstOn = D(Today.AddDays(15)), frequency = "Once" }));
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts")).GetArrayLength());
        var bill = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/bills")).EnumerateArray());
        Assert.False(bill.TryGetProperty("balanceMinor", out _));
        var id = bill.GetProperty("id").GetGuid();
        await Read(await Send(client, $"/bills/{id}/future", new { amountMinor = 1_200_000, category = "School", isVariable = false }, HttpMethod.Put));
        Assert.Equal(1_200_000, Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/bills")).EnumerateArray()).GetProperty("amountMinor").GetInt64());
        await Read(await Send(client, $"/bills/{id}/cancel-future", new { }));
        Assert.False(Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/bills")).EnumerateArray()).GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task UnknownCategoriesAreRejected()
    {
        using var client = await Setup(fixture);
        using var response = await Send(client, "/bills", new { name = "Gym", category = "Fun", amountMinor = 100_000, firstOn = D(Today.AddDays(2)), frequency = "Monthly" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("INVALID_CATEGORY", await response.Content.ReadAsStringAsync());
    }
}
