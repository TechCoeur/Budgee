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
        var factsBefore = await fixture.ChangeRecordCounts(user);
        var results = await Task.WhenAll(Write(client, $"/obligations/{id}/pay", new { amountMinor = 5000 }, key), Write(client, $"/obligations/{id}/pay", new { amountMinor = 5000 }, key));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal((await Json(results[0])).GetProperty("id").GetGuid(), (await Json(results[1])).GetProperty("id").GetGuid());
        Assert.Equal((factsBefore.Audits + 1, factsBefore.Receipts + 1), await fixture.ChangeRecordCounts(user));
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
    public async Task IncomeReceiptPreservesExpectedAmountAndAddsActualAmountOnce()
    {
        var owner = Guid.NewGuid(); using var client = fixture.Client(owner); await Setup(client, 0);
        (await Write(client, "/income-sources", new { name = "Salary", amountMinor = 2_000_000, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var expected = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0];
        var id = expected.GetProperty("id").GetGuid(); var expectedOn = expected.GetProperty("expectedOn").GetString();
        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current");
        Assert.Equal(0, before.GetProperty("confirmedAvailableMinor").GetInt64());
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);
        var key = Guid.NewGuid(); var body = new { actualAmountMinor = 1_950_000, receivedOn = today.ToString("yyyy-MM-dd") };
        (await Write(client, $"/income-events/{id}/receive", body, key)).EnsureSuccessStatusCode();
        (await Write(client, $"/income-events/{id}/receive", body, key)).EnsureSuccessStatusCode();
        Assert.Equal(1_950_000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var received = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0];
        Assert.Equal(2_000_000, received.GetProperty("amountMinor").GetInt64());
        Assert.Equal(1_950_000, received.GetProperty("actualAmountMinor").GetInt64());
        Assert.Equal(today.ToString("yyyy-MM-dd"), received.GetProperty("receivedOn").GetString());
        Assert.Equal(expectedOn, received.GetProperty("expectedOn").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/income-events/{id}/receive", new { actualAmountMinor = 1_900_000, receivedOn = today.ToString("yyyy-MM-dd") }, key)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/income-events/{id}/receive", body)).StatusCode);
    }
    [Fact]
    public async Task FutureIncomeCanBeEditedAndCancelledWithoutEnteringForecast()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100_000);
        (await Write(client, "/income-sources", new { name = "Bonus", amountMinor = 50_000, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        var revisedDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime).AddDays(3);
        (await Write(client, $"/income-events/{id}", new { amountMinor = 60_000, expectedOn = revisedDate.ToString("yyyy-MM-dd") }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var revised = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0];
        Assert.Equal(60_000, revised.GetProperty("amountMinor").GetInt64());
        Assert.Equal(revisedDate.ToString("yyyy-MM-dd"), revised.GetProperty("expectedOn").GetString());
        (await Write(client, $"/income-events/{id}", new { }, method: HttpMethod.Delete)).EnsureSuccessStatusCode();
        var cancelled = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0];
        Assert.NotEqual(JsonValueKind.Null, cancelled.GetProperty("cancelledAt").ValueKind);
        Assert.DoesNotContain((await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current")).GetProperty("timeline").EnumerateArray(), x => x.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/income-events/{id}", new { amountMinor = 1, expectedOn = revisedDate.ToString("yyyy-MM-dd") }, method: HttpMethod.Put)).StatusCode);
    }
    [Fact]
    public async Task CursorPagesReturnEachTenantRecordOnceInStableUuidOrder()
    {
        using var client = fixture.Client(Guid.NewGuid()); using var other = fixture.Client(Guid.NewGuid()); await Setup(client);
        for (var index = 0; index < 3; index++)
            (await Write(client, "/income-sources", new { name = $"Source {index}", amountMinor = 1000 + index, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var first = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events/page?limit=2");
        Assert.Equal(2, first.GetProperty("items").GetArrayLength());
        var cursor = first.GetProperty("nextCursor").GetString(); Assert.NotNull(cursor);
        var second = await client.GetFromJsonAsync<JsonElement>($"/api/v1/income-events/page?limit=2&afterId={cursor}");
        Assert.Equal(1, second.GetProperty("items").GetArrayLength());
        var ids = first.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid())
            .Concat(second.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid())).ToArray();
        Assert.Equal(3, ids.Distinct().Count());
        Assert.Null(second.GetProperty("nextCursor").GetString());
        var foreign = await other.GetFromJsonAsync<JsonElement>("/api/v1/income-events/page?limit=2");
        Assert.Empty(foreign.GetProperty("items").EnumerateArray());
    }
    [Fact]
    public async Task IncomeSourceEditingAndStoppingOnlyAffectExpectedEvents()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 0);
        var created = await Json(await Write(client, "/income-sources", new { name = "Contract work", amountMinor = 80_000, firstOn = Future, frequency = "Weekly" }));
        var sourceId = created.GetProperty("id").GetGuid();
        var eventsBefore = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var receivedId = eventsBefore[0].GetProperty("id").GetGuid();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);
        (await Write(client, $"/income-events/{receivedId}/receive", new { actualAmountMinor = 75_000, receivedOn = today.ToString("yyyy-MM-dd") })).EnsureSuccessStatusCode();

        var source = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-sources"))[0];
        Assert.Equal(sourceId, source.GetProperty("id").GetGuid());
        Assert.Equal("Weekly", source.GetProperty("frequency").GetString());
        Assert.True(source.GetProperty("active").GetBoolean());
        (await Write(client, $"/income-sources/{sourceId}", new { name = "Contract work", amountMinor = 90_000, active = true }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var beforeStop = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var received = Assert.Single(beforeStop.EnumerateArray(), item => item.GetProperty("id").GetGuid() == receivedId);
        Assert.Equal(80_000, received.GetProperty("amountMinor").GetInt64());
        Assert.Equal(75_000, received.GetProperty("actualAmountMinor").GetInt64());
        Assert.Equal(today.ToString("yyyy-MM-dd"), received.GetProperty("receivedOn").GetString());
        Assert.All(beforeStop.EnumerateArray().Where(item => item.GetProperty("id").GetGuid() != receivedId),
            item => Assert.Equal(90_000, item.GetProperty("amountMinor").GetInt64()));
        (await Write(client, $"/income-sources/{sourceId}", new { name = "Contract work", amountMinor = 90_000, active = false }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var afterStop = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var receivedAfterStop = Assert.Single(afterStop.EnumerateArray(), item => item.GetProperty("id").GetGuid() == receivedId);
        Assert.Equal(JsonValueKind.Null, receivedAfterStop.GetProperty("cancelledAt").ValueKind);
        Assert.All(afterStop.EnumerateArray().Where(item => item.GetProperty("id").GetGuid() != receivedId),
            item => Assert.NotEqual(JsonValueKind.Null, item.GetProperty("cancelledAt").ValueKind));
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/v1/income-sources"))[0].GetProperty("active").GetBoolean());
        var forecast = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current");
        Assert.DoesNotContain(forecast.GetProperty("timeline").EnumerateArray(), line => line.GetProperty("kind").GetString() == "ExpectedIncome");
    }
    [Fact]
    public async Task ExtendingAMaterializedIncomeHorizonDoesNotDuplicateDates()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 0);
        var created = await Json(await Write(client, "/income-sources", new { name = "Pension", amountMinor = 100_000, firstOn = Future, frequency = "Monthly" }));
        var sourceId = created.GetProperty("id").GetGuid();
        var initial = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var datesBefore = initial.EnumerateArray().Select(x => x.GetProperty("expectedOn").GetString()).Order().ToArray();
        (await Write(client, $"/income-sources/{sourceId}/extend", new { })).EnsureSuccessStatusCode();
        (await Write(client, $"/income-sources/{sourceId}/extend", new { })).EnsureSuccessStatusCode();
        var expanded = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var datesAfter = expanded.EnumerateArray().Select(x => x.GetProperty("expectedOn").GetString()).Order().ToArray();
        Assert.Equal(datesBefore, datesAfter);
        Assert.Equal(datesAfter.Length, datesAfter.Distinct().Count());
    }
    [Fact]
    public async Task WalletPreferencesAndCashCorrectionsAreAuditableAndIdempotent()
    {
        var user = Guid.NewGuid();
        using var client = fixture.Client(user);
        await Setup(client, 100000);
        (await Write(client, "/income-sources", new { name = "Salary", amountMinor = 5000, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var incomeId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/income-events/{incomeId}/confirm", new { })).EnsureSuccessStatusCode();
        (await Write(client, "/expenses", new { name = "Groceries", amountMinor = 1000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var obligationId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{obligationId}/pay", new { amountMinor = 1000 })).EnsureSuccessStatusCode();
        Assert.Equal(104000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());

        (await Write(client, "/me/preferences", new { bufferMinor = 25000, plannedSavingsMinor = 10000 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var wallet = await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.Equal("PHP", wallet.GetProperty("currency").GetString());
        Assert.Equal("Asia/Manila", wallet.GetProperty("timezone").GetString());
        Assert.Equal(25000, wallet.GetProperty("bufferMinor").GetInt64());
        Assert.Equal(10000, wallet.GetProperty("plannedSavingsMinor").GetInt64());
        Assert.Equal(104000, wallet.GetProperty("availableMinor").GetInt64());

        using var unsupported = await Write(client, "/me/preferences", new { bufferMinor = 0, plannedSavingsMinor = 0, currency = "USD", timezone = "UTC" }, method: HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
        Assert.Equal("UNSUPPORTED_PREFERENCES", (await Json(unsupported)).GetProperty("error").GetProperty("code").GetString());

        var key = Guid.NewGuid();
        var before = await fixture.ChangeRecordCounts(user);
        var first = await Write(client, "/me/adjustments", new { availableMinor = 80000, reason = "Bank balance correction" }, key);
        var retry = await Write(client, "/me/adjustments", new { availableMinor = 80000, reason = "Bank balance correction" }, key);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal((before.Audits + 1, before.Receipts + 1), await fixture.ChangeRecordCounts(user));
        Assert.Equal(80000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(5000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("amountMinor").GetInt64());
        Assert.Equal(1000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments"))[0].GetProperty("amountMinor").GetInt64());

        var events = await fixture.WalletAuditEvents(user);
        var adjustment = Assert.Single(events, e => e.Action == "AvailableCashAdjusted");
        Assert.Equal("Bank balance correction", adjustment.Reason);
        using var details = JsonDocument.Parse(adjustment.DataJson!);
        Assert.Equal(104000, details.RootElement.GetProperty("previousAvailableMinor").GetInt64());
        Assert.Equal(80000, details.RootElement.GetProperty("newAvailableMinor").GetInt64());
        Assert.Single(events, e => e.Action == "WalletPreferencesUpdated");

        var conflict = await Write(client, "/me/adjustments", new { availableMinor = 70000, reason = "Different target" }, key);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var invalidReason = await Write(client, "/me/adjustments", new { availableMinor = 70000, reason = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, invalidReason.StatusCode);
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
    [Fact]
    public async Task RejectedDebtPaymentPreservesCashDebtObligationAuditAndRetryKey()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Setup(client, 1000);
        (await Write(client, "/debts", new { name = "Rollback loan", balanceMinor = 5000, minimumMinor = 2000, annualRateBps = 0, dueOn = Future })).EnsureSuccessStatusCode();
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var cashBefore = await client.GetStringAsync("/api/v1/me");
        var debtBefore = await client.GetStringAsync("/api/v1/debts");
        var obligationBefore = await client.GetStringAsync("/api/v1/obligations");
        var countsBefore = await fixture.ChangeRecordCounts(owner);
        var key = Guid.NewGuid();
        using var rejected = await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 2000 }, key);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal("INSUFFICIENT_CASH", (await Json(rejected)).GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(cashBefore, await client.GetStringAsync("/api/v1/me"));
        Assert.Equal(debtBefore, await client.GetStringAsync("/api/v1/debts"));
        Assert.Equal(obligationBefore, await client.GetStringAsync("/api/v1/obligations"));
        Assert.Equal(countsBefore, await fixture.ChangeRecordCounts(owner));
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());

        (await Write(client, "/income-sources", new { name = "Fixture income", amountMinor = 5000, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        Assert.Equal(1000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var income = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/income-events/{income}/confirm", new { })).EnsureSuccessStatusCode();
        using var successful = await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 2000 }, key);
        Assert.Equal(HttpStatusCode.OK, successful.StatusCode);
        (await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 2000 }, key)).EnsureSuccessStatusCode();
        Assert.Equal(4000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(3000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("balanceMinor").GetInt64());
        Assert.Equal(2000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("paidMinor").GetInt64());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).GetArrayLength());
        Assert.Equal(1, await fixture.PaymentAuditCount(owner));
    }
    [Fact]
    public async Task DatabaseFailureRollsBackCashPaymentAuditAndReceiptTogether()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Setup(client, 1000);
        (await Write(client, "/expenses", new { name = "Rollback fixture", amountMinor = 300, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var walletBefore = await client.GetStringAsync("/api/v1/me");
        var obligationBefore = await client.GetStringAsync("/api/v1/obligations");
        var countsBefore = await fixture.ChangeRecordCounts(owner);
        var key = Guid.NewGuid();
        await fixture.FailMutationDuringSave(owner, obligation, key);
        Assert.Equal(walletBefore, await client.GetStringAsync("/api/v1/me"));
        Assert.Equal(obligationBefore, await client.GetStringAsync("/api/v1/obligations"));
        Assert.Equal(countsBefore, await fixture.ChangeRecordCounts(owner));
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());
        (await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 100 }, key)).EnsureSuccessStatusCode();
        Assert.Equal(900, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var payment = (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments"))[0];
        Assert.Equal(owner, payment.GetProperty("userId").GetGuid());
        Assert.Equal(100, payment.GetProperty("amountMinor").GetInt64());
        Assert.Equal(TimeSpan.Zero, payment.GetProperty("confirmedAt").GetDateTimeOffset().Offset);
        Assert.Equal(1, await fixture.PaymentAuditCount(owner));
    }
}
