using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Budgee.Tests;

public sealed class FoundationTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Theory]
    [InlineData("/health/live", "ok")]
    [InlineData("/health/ready", "ready")]
    public async Task AnonymousHealthChecksUseMigratedRestrictedConnection(string path, string expected)
    {
        using var client = fixture.Client();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expected, body.GetProperty("status").GetString());
        Assert.Single(body.EnumerateObject());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Single(response.Headers.GetValues("X-Request-Id"));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    [Fact]
    public async Task OpeningSetupDerivesOwnerAndPreferencesFromSession()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me")
        {
            Content = JsonContent.Create(new { userId = Guid.NewGuid(), availableMinor = 12345, bufferMinor = 100, plannedSavingsMinor = 200 })
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var wallet = await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.Equal(owner, wallet.GetProperty("userId").GetGuid());
        Assert.Equal("PHP", wallet.GetProperty("currency").GetString());
        Assert.Equal("Asia/Manila", wallet.GetProperty("timezone").GetString());
        Assert.Equal(12345, wallet.GetProperty("availableMinor").GetInt64());
    }

    [Fact]
    public async Task ReapplyingMigrationsPreservesFinancialRecordsAndRetryReceipts()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        async Task<JsonElement> Write(string path, object body, Guid key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
            request.Headers.Add("Idempotency-Key", key.ToString());
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        await Write("/me", new { availableMinor = 12345, bufferMinor = 100, plannedSavingsMinor = 200 }, Guid.NewGuid());
        var due = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime).AddDays(1);
        await Write("/expenses", new { name = "Foundation fixture", amountMinor = 300, firstOn = due, frequency = "Once", essential = true }, Guid.NewGuid());
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var key = Guid.NewGuid();
        var payment = await Write($"/obligations/{obligation}/pay", new { amountMinor = 100 }, key);
        var walletBefore = await client.GetStringAsync("/api/v1/me");
        var obligationsBefore = await client.GetStringAsync("/api/v1/obligations");
        var paymentsBefore = await client.GetStringAsync("/api/v1/payments");

        await fixture.ReapplyMigrations();

        Assert.Equal(walletBefore, await client.GetStringAsync("/api/v1/me"));
        Assert.Equal(obligationsBefore, await client.GetStringAsync("/api/v1/obligations"));
        Assert.Equal(paymentsBefore, await client.GetStringAsync("/api/v1/payments"));
        var replay = await Write($"/obligations/{obligation}/pay", new { amountMinor = 100 }, key);
        Assert.Equal(payment.GetProperty("id").GetGuid(), replay.GetProperty("id").GetGuid());
        Assert.Equal(walletBefore, await client.GetStringAsync("/api/v1/me"));
        Assert.Equal(1, await fixture.PaymentAuditCount(owner));
        var items = JsonSerializer.Deserialize<JsonElement>(paymentsBefore);
        Assert.Equal(TimeSpan.Zero, items[0].GetProperty("confirmedAt").GetDateTimeOffset().Offset);
    }
}
