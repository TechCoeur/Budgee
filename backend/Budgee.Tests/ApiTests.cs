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
    public async Task AnotherUserCannotCorrectPayment()
    {
        using var alice = fixture.Client(Guid.NewGuid()); using var bob = fixture.Client(Guid.NewGuid());
        await Setup(alice); await Setup(bob);
        (await Write(alice, "/expenses", new { name = "Rent", amountMinor = 1000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await alice.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Write(alice, $"/obligations/{id}/pay", new { amountMinor = 100 }); payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/payments/{paymentId}/reverse", new { reason = "Not mine" })).StatusCode);
        Assert.Empty((await bob.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());
        Assert.Empty((await bob.GetFromJsonAsync<JsonElement>("/api/v1/payment-corrections")).EnumerateArray());
    }
    [Fact]
    public async Task DeficitCanBePartlyRecoveredWithoutChangingHistory()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100);
        (await Write(client, "/expenses", new { name = "Bill", amountMinor = 1000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1000, reportedActual = true, reason = "Paid bill" });
        payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 100, principalMinor = (long?)null, reason = "Refund" })).EnsureSuccessStatusCode();
        Assert.Equal(-800, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var corrected = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0];
        Assert.Equal(900, corrected.GetProperty("amountMinor").GetInt64());
        Assert.Equal(900, corrected.GetProperty("paidMinor").GetInt64());
        (await Write(client, "/income-sources", new { name = "Wages", amountMinor = 200, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var incomeId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/income-events/{incomeId}/confirm", new { })).EnsureSuccessStatusCode();
        Assert.Equal(-600, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
    }
    [Fact]
    public async Task FinalActualBelowEstimateClosesPlannedExpense()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/expenses", new { name = "Power", amountMinor = 2000, firstOn = Future, frequency = "Once", essential = true, isVariable = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{id}/reservation", new { amountMinor = 2000 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1500, reportedActual = true, reason = "Final bill" })).EnsureSuccessStatusCode();
        var item = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0];
        Assert.Equal(2000, item.GetProperty("originalEstimateMinor").GetInt64());
        Assert.Equal(1500, item.GetProperty("amountMinor").GetInt64());
        Assert.Equal(-500, item.GetProperty("actualVarianceMinor").GetInt64());
        Assert.Equal(0, item.GetProperty("reservedMinor").GetInt64());
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current")).GetProperty("breakdown").GetProperty("essentialsMinor").GetInt64());
    }
    [Fact]
    public async Task PartialRefundsCannotExceedOriginalPayment()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/expenses", new { name = "Transport", amountMinor = 3000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 2000 }); payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 500, principalMinor = (long?)null, reason = "Merchant refund" })).EnsureSuccessStatusCode();
        (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Adjustment", amountMinor = 1000, principalMinor = (long?)null, reason = "Correct actual amount" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 600, principalMinor = (long?)null, reason = "Too much" })).StatusCode);
        Assert.Equal(9500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("paidMinor").GetInt64());
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payment-corrections")).GetArrayLength());
    }
    [Fact]
    public async Task ExtraDebtPaymentCannotSpendProtectedMoney()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 50000, minimumMinor = 3000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Once" })).EnsureSuccessStatusCode();
        (await Write(client, "/expenses", new { name = "Food", amountMinor = 4000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var debtId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/debts/{debtId}/extra-payment", new { amountMinor = 4000, principalMinor = 4000 })).StatusCode);
        (await Write(client, $"/debts/{debtId}/extra-payment", new { amountMinor = 3000, principalMinor = 3000 })).EnsureSuccessStatusCode();
        var debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(47000, debt.GetProperty("balanceMinor").GetInt64());
        Assert.Equal(7000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
    }
    [Fact]
    public async Task ReportedOverspendAndReversalKeepOriginalPayment()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 1000);
        (await Write(client, "/expenses", new { name = "Electricity", amountMinor = 1000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1200 })).StatusCode);
        var key = Guid.NewGuid();
        var response = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1200, reportedActual = true, reason = "Actual bill" }, key);
        response.EnsureSuccessStatusCode();
        (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1200, reportedActual = true, reason = "Actual bill" }, key)).EnsureSuccessStatusCode();
        var paymentId = (await Json(response)).GetProperty("id").GetGuid();
        var item = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0];
        Assert.Equal(1000, item.GetProperty("originalEstimateMinor").GetInt64());
        Assert.Equal(1200, item.GetProperty("paidMinor").GetInt64());
        Assert.Equal(-200, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var forecast = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current");
        Assert.Equal(0, forecast.GetProperty("safeToSpendMinor").GetInt64());
        Assert.NotEmpty(forecast.GetProperty("shortages").EnumerateArray());
        (await Write(client, $"/payments/{paymentId}/reverse", new { reason = "Duplicate bill" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/payments/{paymentId}/reverse", new { reason = "Duplicate bill" })).StatusCode);
        Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());
        Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/payment-corrections")).EnumerateArray());
        Assert.Equal(1000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
    }
    [Fact]
    public async Task DebtRefundRestoresOnlyStatedPrincipal()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 10000, minimumMinor = 1000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Once" })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1000, principalMinor = 800, interestMinor = 200 });
        payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 400, principalMinor = 300, reason = "Creditor refund" })).EnsureSuccessStatusCode();
        Assert.Equal(9500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("balanceMinor").GetInt64());
        Assert.Equal(9400, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 600, principalMinor = 600, reason = "Bad allocation" })).StatusCode);
    }
    [Fact]
    public async Task DebtStatementCorrectionIsAuditedAndTenantScoped()
    {
        using var alice = fixture.Client(Guid.NewGuid()); using var bob = fixture.Client(Guid.NewGuid());
        await Setup(alice); await Setup(bob);
        (await Write(alice, "/debts", new { name = "Loan", balanceMinor = 10000, minimumMinor = 1000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Once" })).EnsureSuccessStatusCode();
        var id = (await alice.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/debts/{id}/balance-correction", new { newBalanceMinor = 9000, reason = "Statement" })).StatusCode);
        (await Write(alice, $"/debts/{id}/balance-correction", new { newBalanceMinor = 9000, reason = "Statement" })).EnsureSuccessStatusCode();
        var correction = (await alice.GetFromJsonAsync<JsonElement>("/api/v1/debt-balance-corrections"))[0];
        Assert.Equal(10000, correction.GetProperty("previousBalanceMinor").GetInt64());
        Assert.Equal(9000, correction.GetProperty("newBalanceMinor").GetInt64());
        Assert.Empty((await bob.GetFromJsonAsync<JsonElement>("/api/v1/debt-balance-corrections")).EnumerateArray());
    }
    [Fact]
    public async Task DebtFutureEditKeepsConfirmedHistory()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100000);
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 50000, minimumMinor = 3000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Monthly" })).EnsureSuccessStatusCode();
        var debtId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("id").GetGuid();
        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var first = before.EnumerateArray().OrderBy(x => x.GetProperty("dueOn").GetString()).First().GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 1000, principalMinor = 900, interestMinor = 100 })).EnsureSuccessStatusCode();
        var next = DateOnly.Parse(Future).AddMonths(1).ToString("yyyy-MM-dd");
        (await Write(client, $"/debts/{debtId}/future", new { minimumMinor = 4000, dueOn = next, annualRateBps = (int?)null,
            type = "Loan", frequency = "Monthly" }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var preserved = after.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == first);
        Assert.Equal(1000, preserved.GetProperty("paidMinor").GetInt64());
        Assert.False(preserved.GetProperty("isCancelled").GetBoolean());
        Assert.Contains(after.EnumerateArray(), x => x.GetProperty("amountMinor").GetInt64() == 4000 && !x.GetProperty("isCancelled").GetBoolean());
    }
    [Fact]
    public async Task DebtScheduleAndAllocationPreservePrincipalAndUnknownRates()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100000);
        (await Write(client, "/debts", new { name = "Card", balanceMinor = 50000, minimumMinor = 3000, annualRateBps = (int?)null,
            dueOn = Future, type = "CreditCard", frequency = "Monthly" })).EnsureSuccessStatusCode();
        var debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(JsonValueKind.Null, debt.GetProperty("annualRateBps").ValueKind);
        var obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        Assert.True(obligations.GetArrayLength() >= 2);
        var first = obligations.EnumerateArray().OrderBy(x => x.GetProperty("dueOn").GetString()).First().GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 1000 })).StatusCode);
        (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 1000, principalMinor = 800, interestMinor = 200, feesMinor = 0 })).EnsureSuccessStatusCode();
        debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(49200, debt.GetProperty("balanceMinor").GetInt64());
        (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 500, allocationUnknown = true })).EnsureSuccessStatusCode();
        debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(49200, debt.GetProperty("balanceMinor").GetInt64());
    }
    [Fact]
    public async Task FutureExpenseEditPreservesPaidFactsAndReservations()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100000);
        (await Write(client, "/expenses", new { name = "Electricity", amountMinor = 20000, firstOn = Future, frequency = "Monthly", essential = true, category = "Utilities", isVariable = true })).EnsureSuccessStatusCode();
        var obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var ordered = obligations.EnumerateArray().OrderBy(x => x.GetProperty("dueOn").GetString()).ToList();
        var first = ordered[0].GetProperty("id").GetGuid();
        var second = ordered[1].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 5000 })).EnsureSuccessStatusCode();
        (await Write(client, $"/obligations/{second}/reservation", new { amountMinor = 10000 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/expenses/{first}/future", new { amountMinor = 5000, essential = true, category = "Utilities", isVariable = true }, method: HttpMethod.Put)).StatusCode);
        (await Write(client, $"/expenses/{first}/future", new { amountMinor = 25000, essential = false, category = "Home", isVariable = true }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var paid = obligations.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == first);
        var future = obligations.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == second);
        Assert.Equal(20000, paid.GetProperty("amountMinor").GetInt64());
        Assert.Equal(25000, future.GetProperty("amountMinor").GetInt64());
        Assert.Equal(5000, paid.GetProperty("paidMinor").GetInt64());
        Assert.Equal(10000, future.GetProperty("reservedMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/expenses/{first}/cancel-future", new { })).StatusCode);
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
