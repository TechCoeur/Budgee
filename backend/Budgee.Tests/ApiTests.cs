using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
namespace Budgee.Tests;

public sealed class ApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body, Guid? key = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return await client.SendAsync(request);
    }
    private static async Task Setup(HttpClient client, long cash = 100000) =>
        Assert.Equal(HttpStatusCode.OK, (await Write(client, "/me", new { availableMinor = cash, bufferMinor = 0, plannedSavingsMinor = 0 })).StatusCode);
    private static async Task<JsonElement> Json(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<JsonElement>());
    private static string Future => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime).AddDays(2).ToString("yyyy-MM-dd");
    [Fact] public async Task MissingTokenCannotReadFinancialRecords() => Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client().GetAsync("/api/v1/debts")).StatusCode);
    [Theory]
    [InlineData("wrong-audience", "authenticated", false, false, false)]
    [InlineData("authenticated", null, false, false, false)]
    [InlineData("authenticated", "authenticated", true, false, false)]
    [InlineData("authenticated", "authenticated", false, true, false)]
    [InlineData("authenticated", "authenticated", false, false, true)]
    public async Task InvalidTokensRejected(string audience, string? role, bool expired, bool wrongKey, bool anonymous)
    {
        using var client = fixture.Client(Guid.NewGuid(), audience, role, expired, wrongKey, anonymous);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/debts")).StatusCode);
    }
    [Fact]
    public async Task WrongIssuerIsRejected()
    {
        using var client = fixture.Client(Guid.NewGuid(), issuer: "https://untrusted.example/auth/v1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/debts")).StatusCode);
    }
    [Fact]
    public async Task CrossUserReadsWritesAndForeignKeysAreRejected()
    {
        var owner = Guid.NewGuid(); using var alice = fixture.Client(owner); using var bob = fixture.Client(Guid.NewGuid());
        await Setup(alice); await Setup(bob);
        (await Write(alice, "/expenses", new { name = "Rent", amountMinor = 10000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var items = await alice.GetFromJsonAsync<JsonElement>("/api/v1/obligations"); var id = items[0].GetProperty("id").GetGuid();
        Assert.Equal(0, (await bob.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/obligations/{id}/pay", new { amountMinor = 100 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/obligations/{id}/reservation", new { amountMinor = 100 }, method: HttpMethod.Put)).StatusCode);
        await fixture.CheckOwnershipConstraint(Guid.NewGuid(), id);
    }
    [Fact]
    public async Task ConcurrentRetriesRecordExactlyOnePaymentAndAudit()
    {
        var user = Guid.NewGuid();
        using var client = fixture.Client(user); await Setup(client);
        (await Write(client, "/expenses", new { name = "Rent", amountMinor = 10000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{id}/reservation", new { amountMinor = 10000 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var key = Guid.NewGuid();
        var results = await Task.WhenAll(Write(client, $"/obligations/{id}/pay", new { amountMinor = 5000 }, key), Write(client, $"/obligations/{id}/pay", new { amountMinor = 5000 }, key));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).GetArrayLength());
        Assert.Equal(1, await fixture.PaymentAuditCount(user));
        var wallet = await client.GetFromJsonAsync<JsonElement>("/api/v1/me"); Assert.Equal(95000, wallet.GetProperty("availableMinor").GetInt64());
        var item = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0]; Assert.Equal(5000, item.GetProperty("reservedMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 4000 }, key)).StatusCode);
        var forecast = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"); Assert.Equal(90000, forecast.GetProperty("safeToSpendMinor").GetInt64());
    }
    [Fact]
    public async Task IncomeConfirmationIsIdempotentAndChangesConfirmedCashOnce()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 0);
        (await Write(client, "/income-sources", new { name = "Salary", amountMinor = 12345, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"); Assert.Equal(0, before.GetProperty("safeToSpendMinor").GetInt64());
        var key = Guid.NewGuid(); (await Write(client, $"/income-events/{id}/confirm", new { }, key)).EnsureSuccessStatusCode();
        (await Write(client, $"/income-events/{id}/confirm", new { }, key)).EnsureSuccessStatusCode();
        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"); Assert.Equal(12345, after.GetProperty("safeToSpendMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/income-events/{id}/confirm", new { })).StatusCode);
    }
    [Fact]
    public async Task MissingKeyNegativeMoneyAndUndefinedFrequencyAreRejected()
    {
        using var client = fixture.Client(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/me", new { availableMinor = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, "/me", new { availableMinor = -1, bufferMinor = 0, plannedSavingsMinor = 0 })).StatusCode);
        await Setup(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, "/income-sources", new { name = "Salary", amountMinor = 100, firstOn = Future, frequency = 99 })).StatusCode);
    }
}
