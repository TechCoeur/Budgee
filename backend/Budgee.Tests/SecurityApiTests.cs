using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;

namespace Budgee.Tests;

public sealed class SecurityApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static string Due => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime).AddDays(1).ToString("yyyy-MM-dd");
    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body, Guid? key = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return await client.SendAsync(request);
    }
    private static async Task Setup(HttpClient client, long cash = 10000) =>
        Assert.Equal(HttpStatusCode.OK, (await Write(client, "/me", new { availableMinor = cash, bufferMinor = 0, plannedSavingsMinor = 0 })).StatusCode);

    [Theory]
    [InlineData("sub", null)]
    [InlineData("sub", "not-a-user")]
    [InlineData("sub", "00000000-0000-0000-0000-000000000000")]
    [InlineData("session_id", null)]
    [InlineData("session_id", "not-a-session")]
    [InlineData("session_id", "00000000-0000-0000-0000-000000000000")]
    [InlineData("is_anonymous", null)]
    [InlineData("is_anonymous", "false")]
    [InlineData("is_anonymous", "unexpected")]
    [InlineData("role", "service_role")]
    public async Task IncompleteOrMalformedSignedSessionIsRejected(string field, string? value)
    {
        using var client = fixture.Client(Guid.NewGuid(), editClaims: claims =>
        {
            claims.RemoveAll(c => c.Type == field);
            // String "false" must not substitute for the provider's boolean false.
            if (value is not null) claims.Add(new Claim(field, value));
        });
        using var response = await client.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("error_description", response.Headers.WwwAuthenticate.ToString());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task MissingExpiryAndFutureTokensAreRejected(bool missingExpiry, bool future)
    {
        using var client = fixture.Client(Guid.NewGuid(), missingExpiry: missingExpiry, future: future);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }

    [Theory]
    [InlineData("sub")]
    [InlineData("role")]
    [InlineData("session_id")]
    [InlineData("is_anonymous")]
    public async Task AmbiguousSignedClaimsAreRejected(string field)
    {
        using var client = fixture.Client(Guid.NewGuid(), editClaims: claims => claims.Add(claims.Single(c => c.Type == field)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task SameKeyIsScopedToItsUser()
    {
        var alice = Guid.NewGuid(); var bob = Guid.NewGuid(); var key = Guid.NewGuid();
        using var a = fixture.Client(alice); using var b = fixture.Client(bob);
        var writes = await Task.WhenAll(Write(a, "/me", new { availableMinor = 100, bufferMinor = 0, plannedSavingsMinor = 0 }, key),
            Write(b, "/me", new { availableMinor = 200, bufferMinor = 0, plannedSavingsMinor = 0 }, key));
        Assert.All(writes, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(100, (await a.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(200, (await b.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal((1, 1), await fixture.ChangeRecordCounts(alice)); Assert.Equal((1, 1), await fixture.ChangeRecordCounts(bob));
    }

    [Fact]
    public async Task EveryFinancialEndpointRequiresAuthentication()
    {
        using var client = fixture.Client();
        var id = Guid.NewGuid();
        var routes = new (HttpMethod Method, string Path)[]
        {
            (HttpMethod.Get, "/me"), (HttpMethod.Post, "/me"),
            (HttpMethod.Get, "/income-events"), (HttpMethod.Post, "/income-sources"),
            (HttpMethod.Post, $"/income-events/{id}/confirm"),
            (HttpMethod.Get, "/debts"), (HttpMethod.Post, "/debts"), (HttpMethod.Post, "/expenses"),
            (HttpMethod.Get, "/obligations"), (HttpMethod.Post, $"/obligations/{id}/pay"),
            (HttpMethod.Put, $"/obligations/{id}/reservation"), (HttpMethod.Get, "/payments"), (HttpMethod.Get, "/plans/current")
        };
        foreach (var (method, path) in routes)
        {
            using var response = await Write(client, path, new { }, method: method);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        }
    }

    [Fact]
    public async Task EveryReadAndIdentifierWritePreservesTenantIsolation()
    {
        var owner = Guid.NewGuid(); var other = Guid.NewGuid();
        using var alice = fixture.Client(owner); using var bob = fixture.Client(other);
        await Setup(alice); await Setup(bob, 80000);
        (await Write(alice, "/income-sources", new { userId = other, name = "Private income marker", amountMinor = 333, firstOn = Due, frequency = "Once" })).EnsureSuccessStatusCode();
        (await Write(alice, "/debts", new { userId = other, name = "Private debt marker", balanceMinor = 5000, minimumMinor = 1000, annualRateBps = 0, dueOn = Due })).EnsureSuccessStatusCode();
        (await Write(alice, "/expenses", new { userId = other, name = "Private expense marker", amountMinor = 1000, firstOn = Due, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var obligations = await alice.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var income = (await alice.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        var expense = obligations.EnumerateArray().Single(item => item.GetProperty("debtId").ValueKind == JsonValueKind.Null);
        (await Write(alice, $"/obligations/{expense.GetProperty("id").GetGuid()}/pay", new { amountMinor = 100 })).EnsureSuccessStatusCode();
        var aliceBefore = await Snapshot(alice); var bobBefore = await Snapshot(bob);
        var counts = await fixture.ChangeRecordCounts(other);
        foreach (var item in obligations.EnumerateArray())
        {
            var id = item.GetProperty("id").GetGuid();
            Assert.Equal(owner, item.GetProperty("userId").GetGuid());
            using var pay = await Write(bob, $"/obligations/{id}/pay", new { amountMinor = 100 });
            using var reserve = await Write(bob, $"/obligations/{id}/reservation", new { amountMinor = 100 }, method: HttpMethod.Put);
            Assert.Equal(HttpStatusCode.NotFound, pay.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, reserve.StatusCode);
            var error = (await pay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
            Assert.Equal("NOT_FOUND", error.GetProperty("code").GetString());
            Assert.Equal("Record not found.", error.GetProperty("message").GetString());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/income-events/{income}/confirm", new { })).StatusCode);
        Assert.Equal(aliceBefore, await Snapshot(alice)); Assert.Equal(bobBefore, await Snapshot(bob));
        Assert.Equal(counts, await fixture.ChangeRecordCounts(other));
        foreach (var path in new[] { "/income-events", "/debts", "/obligations", "/payments" })
            Assert.Empty((await bob.GetFromJsonAsync<JsonElement>("/api/v1" + path)).EnumerateArray());
        Assert.Equal(80000, (await bob.GetFromJsonAsync<JsonElement>("/api/v1/plans/current")).GetProperty("safeToSpendMinor").GetInt64());
    }

    private static async Task<string[]> Snapshot(HttpClient client) => await Task.WhenAll(new[] { "/me", "/income-events", "/debts", "/obligations", "/payments" }.Select(p => client.GetStringAsync("/api/v1" + p)));

    [Fact]
    public async Task ExpiredSessionCannotPayOrReserveAndLeavesFinancialFactsUnchanged()
    {
        var owner = Guid.NewGuid();
        using var valid = fixture.Client(owner);
        using var expired = fixture.Client(owner, expired: true);
        await Setup(valid);
        (await Write(valid, "/expenses", new { name = "Expired-session fixture", amountMinor = 1000, firstOn = Due, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var obligation = (await valid.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var before = await Snapshot(valid);
        var counts = await fixture.ChangeRecordCounts(owner);

        foreach (var (suffix, method) in new[] { ("pay", HttpMethod.Post), ("reservation", HttpMethod.Put) })
        {
            using var response = await Write(expired, $"/obligations/{obligation}/{suffix}", new { amountMinor = 100 }, method: method);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.DoesNotContain("error_description", response.Headers.WwwAuthenticate.ToString());
        }

        Assert.Equal(before, await Snapshot(valid));
        Assert.Equal(counts, await fixture.ChangeRecordCounts(owner));
        Assert.Empty((await valid.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());
    }

    [Fact]
    public async Task ConcurrentMismatchedKeysAndDifferentPaymentsCannotDoubleSpend()
    {
        var owner = Guid.NewGuid(); using var client = fixture.Client(owner); await Setup(client, 1000);
        (await Write(client, "/expenses", new { name = "Concurrent expense", amountMinor = 2000, firstOn = Due, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var before = await fixture.ChangeRecordCounts(owner); var key = Guid.NewGuid();
        var mismatch = await Task.WhenAll(Write(client, $"/obligations/{id}/pay", new { amountMinor = 100 }, key), Write(client, $"/obligations/{id}/pay", new { amountMinor = 200 }, key));
        Assert.Single(mismatch, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(mismatch, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal((before.Audits + 1, before.Receipts + 1), await fixture.ChangeRecordCounts(owner));
        using var conflict = await Write(client, $"/obligations/{id}/reservation", new { amountMinor = 100 }, key, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await conflict.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());
        var differentKeys = await Task.WhenAll(Write(client, $"/obligations/{id}/pay", new { amountMinor = 700 }), Write(client, $"/obligations/{id}/pay", new { amountMinor = 700 }));
        Assert.Single(differentKeys, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(differentKeys, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).GetArrayLength());
        Assert.Equal(2, await fixture.PaymentAuditCount(owner));
        Assert.Equal((before.Audits + 2, before.Receipts + 2), await fixture.ChangeRecordCounts(owner));
        var paid = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("paidMinor").GetInt64();
        Assert.Equal(1000 - paid, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
    }

    [Fact]
    public async Task RateLimitIsPerUserAndRejectedWriteLeavesNoFacts()
    {
        var owner = Guid.NewGuid(); using var alice = fixture.Client(owner); using var bob = fixture.Client(Guid.NewGuid());
        await Setup(alice); var before = await fixture.ChangeRecordCounts(owner);
        for (var i = 0; i < 119; i++) Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync("/api/v1/me")).StatusCode);
        using var rejected = await Write(alice, "/expenses", new { name = "Limited expense", amountMinor = 100, firstOn = Due, frequency = "Once", essential = true });
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.InRange(int.Parse(Assert.Single(rejected.Headers.GetValues("Retry-After"))), 1, 60);
        var error = (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
        Assert.Equal("RATE_LIMITED", error.GetProperty("code").GetString());
        Assert.Equal(Assert.Single(rejected.Headers.GetValues("X-Request-Id")), error.GetProperty("requestId").GetString());
        Assert.Equal(before, await fixture.ChangeRecordCounts(owner));
        await Setup(bob); Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task DatabaseFailureRedactsResponseAndFrameworkLogs()
    {
        var marker = "PRIVATE_SQL_MARKER_" + Guid.NewGuid().ToString("N");
        using var client = fixture.Client(Guid.NewGuid());
        await fixture.OwnerSql($"CREATE FUNCTION budgee.security_test_failure() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION '{marker}'; END $$; CREATE TRIGGER security_test_failure BEFORE INSERT ON budgee.wallets FOR EACH ROW EXECUTE FUNCTION budgee.security_test_failure();");
        try
        {
            using var response = await Write(client, "/me", new { availableMinor = 987654321, bufferMinor = 0, plannedSavingsMinor = 0 });
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(marker, body); Assert.DoesNotContain("987654321", body); Assert.DoesNotContain("Npgsql", body);
            var error = JsonSerializer.Deserialize<JsonElement>(body).GetProperty("error");
            Assert.Equal("SERVER_ERROR", error.GetProperty("code").GetString());
            Assert.Equal(Assert.Single(response.Headers.GetValues("X-Request-Id")), error.GetProperty("requestId").GetString());
            var logs = string.Join('\n', fixture.Logs);
            Assert.Contains("Request failed:", logs); Assert.DoesNotContain(marker, logs); Assert.DoesNotContain("987654321", logs);
            Assert.DoesNotContain("INSERT INTO", logs);
            // Safe diagnostics: where it failed, the SQLSTATE and the table, never values.
            Assert.Contains("Request failed: DbUpdateException, inner PostgresException, at BudgetStore.Mutate, PostgreSQL SQLSTATE P0001", logs);
            Assert.Contains("operation HTTP: POST /api/v1/me", logs);
        }
        finally { await fixture.OwnerSql("DROP TRIGGER security_test_failure ON budgee.wallets; DROP FUNCTION budgee.security_test_failure()"); }
    }
}
