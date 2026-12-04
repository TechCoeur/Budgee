using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
namespace Budgee.Tests;

// BG-56: record debt payments with reference and receipt, review history and period reports.
public sealed class DebtPaymentTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    internal static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13];
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static string Day(int days) => Today.AddDays(days).ToString("yyyy-MM-dd");
    internal static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body, Guid? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return await client.SendAsync(request);
    }
    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static async Task<long> Cash(HttpClient client) => (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64();
    private static async Task<long> Balance(HttpClient client, Guid debt) => (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))
        .EnumerateArray().Single(d => d.GetProperty("id").GetGuid() == debt).GetProperty("balanceMinor").GetInt64();
    internal static async Task<Guid> Loan(HttpClient client, long cash = 500_000, long balance = 1_000_000)
    {
        await Read(await Write(client, "/me", new { availableMinor = cash, bufferMinor = 0, plannedSavingsMinor = 0 }));
        return (await Read(await Write(client, "/debts", new { name = "Loan", balanceMinor = balance, minimumMinor = 50_000,
            annualRateBps = 1200, dueOn = Day(5), type = "Loan", frequency = "Monthly" }))).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task OnlyConfirmedPrincipalReducesTheLoanAndCashMovesOnce()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client);
        var key = Guid.NewGuid();
        var body = new { amountMinor = 100_000, actualOn = Day(0), principalMinor = 80_000, interestMinor = 20_000,
            reference = "OR-12345", receipt = new { fileName = "receipt.png", contentType = "image/png", data = Png } };
        var first = await Read(await Write(client, $"/debts/{debt}/payments", body, key));
        var retry = await Read(await Write(client, $"/debts/{debt}/payments", body, key));
        Assert.Equal(first.GetProperty("id").GetGuid(), retry.GetProperty("id").GetGuid());

        Assert.Equal(920_000, await Balance(client, debt));
        Assert.Equal(400_000, await Cash(client));
        var history = await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debt}/payments");
        var payment = Assert.Single(history.GetProperty("payments").EnumerateArray());
        Assert.Equal("OR-12345", payment.GetProperty("reference").GetString());
        Assert.True(payment.GetProperty("hasReceipt").GetBoolean());
        Assert.Equal("known", payment.GetProperty("principalImpact").GetString());
        Assert.Equal("DebtAdditional", payment.GetProperty("obligationKind").GetString());
        Assert.False(payment.TryGetProperty("data", out _));

        using var receipt = await client.GetAsync($"/api/v1/payments/{first.GetProperty("id").GetGuid()}/receipt");
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        Assert.Equal("no-store", receipt.Headers.CacheControl?.ToString());
        Assert.Equal(Png, (await receipt.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetBytesFromBase64());
    }

    [Fact]
    public async Task UnknownAllocationIsShownWithoutAssertingAPrincipalReduction()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client);
        await Read(await Write(client, $"/debts/{debt}/payments", new { amountMinor = 100_000, allocationUnknown = true }));
        Assert.Equal(1_000_000, await Balance(client, debt));
        Assert.Equal(400_000, await Cash(client));
        var payment = Assert.Single((await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debt}/payments")).GetProperty("payments").EnumerateArray());
        Assert.Equal("unknown", payment.GetProperty("principalImpact").GetString());
        var report = await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debt}/report?from={Day(-1)}&to={Day(0)}");
        Assert.Equal(0, report.GetProperty("knownPrincipalMinor").GetInt64());
        Assert.Equal(100_000, report.GetProperty("unknownAllocationMinor").GetInt64());
        Assert.Contains(report.GetProperty("uncertainties").EnumerateArray(), u => u.GetString()!.Contains("unknown principal and interest split"));
    }

    [Fact]
    public async Task ScheduledPaymentsSupportPartialPaymentsButNotOverpayment()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client);
        var due = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .Where(o => o.GetProperty("debtId").GetString() == debt.ToString()).OrderBy(o => o.GetProperty("dueOn").GetString()).First();
        var dueId = due.GetProperty("id").GetGuid();
        using var over = await Write(client, $"/debts/{debt}/payments", new { amountMinor = 60_000, obligationId = dueId, allocationUnknown = true });
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        await Read(await Write(client, $"/debts/{debt}/payments", new { amountMinor = 20_000, obligationId = dueId, principalMinor = 15_000, interestMinor = 5_000 }));
        var after = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray().Single(o => o.GetProperty("id").GetGuid() == dueId);
        Assert.Equal(20_000, after.GetProperty("paidMinor").GetInt64());
        Assert.Equal(985_000, await Balance(client, debt));
        var report = await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debt}/report?from={Day(0)}&to={Day(30)}");
        Assert.Equal(20_000, report.GetProperty("paidTowardDueMinor").GetInt64());
        Assert.Equal(50_000, report.GetProperty("dueMinor").GetInt64());
        Assert.Equal("partially_paid", report.GetProperty("due")[0].GetProperty("status").GetString());

        // A different debt's scheduled payment cannot be used.
        var other = (await Read(await Write(client, "/debts", new { name = "Other", balanceMinor = 100_000, minimumMinor = 10_000,
            annualRateBps = 0, dueOn = Day(3), type = "Loan", frequency = "Once" }))).GetProperty("id").GetGuid();
        using var wrongDebt = await Write(client, $"/debts/{other}/payments", new { amountMinor = 1_000, obligationId = dueId, allocationUnknown = true });
        Assert.Equal(HttpStatusCode.Conflict, wrongDebt.StatusCode);
    }

    [Fact]
    public async Task RetryAndReversalKeepTheOriginalAuditRecord()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client);
        var key = Guid.NewGuid();
        var body = new { amountMinor = 100_000, principalMinor = 80_000, interestMinor = 20_000, reference = "TX-1" };
        var id = (await Read(await Write(client, $"/debts/{debt}/payments", body, key))).GetProperty("id").GetGuid();
        await Read(await Write(client, $"/debts/{debt}/payments", body, key));
        using var conflict = await Write(client, $"/debts/{debt}/payments", new { amountMinor = 90_000, principalMinor = 70_000, interestMinor = 20_000, reference = "TX-1" }, key);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        await Read(await Write(client, $"/payments/{id}/reverse", new { reason = "Bank reversed the transfer" }));

        Assert.Equal(1_000_000, await Balance(client, debt));
        Assert.Equal(500_000, await Cash(client));
        var payment = Assert.Single((await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debt}/payments")).GetProperty("payments").EnumerateArray());
        Assert.Equal(100_000, payment.GetProperty("amountMinor").GetInt64());
        Assert.Equal("TX-1", payment.GetProperty("reference").GetString());
        Assert.Equal("reversed", payment.GetProperty("status").GetString());
        Assert.Equal(0, payment.GetProperty("netAmountMinor").GetInt64());
        Assert.Equal("Reversal", Assert.Single(payment.GetProperty("corrections").EnumerateArray()).GetProperty("kind").GetString());
    }

    [Fact]
    public async Task ReportReconcilesPaymentsInterestAndReversals()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client, cash: 1_000_000);
        await Read(await Write(client, $"/debts/{debt}/payments", new { amountMinor = 100_000, actualOn = Day(-2), principalMinor = 80_000, interestMinor = 15_000, feesMinor = 5_000 }));
        var reversed = (await Read(await Write(client, $"/debts/{debt}/payments", new { amountMinor = 50_000, actualOn = Day(-1), principalMinor = 50_000 }))).GetProperty("id").GetGuid();
        await Read(await Write(client, $"/debts/{debt}/payments", new { amountMinor = 30_000, allocationUnknown = true }));
        await Read(await Write(client, $"/payments/{reversed}/reverse", new { reason = "Duplicate entry" }));

        var report = await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debt}/report?from={Day(-7)}&to={Day(0)}");
        Assert.Equal(180_000, report.GetProperty("totalPaidMinor").GetInt64());
        Assert.Equal(130_000, report.GetProperty("knownPrincipalMinor").GetInt64());
        Assert.Equal(15_000, report.GetProperty("interestMinor").GetInt64());
        Assert.Equal(5_000, report.GetProperty("feesMinor").GetInt64());
        Assert.Equal(30_000, report.GetProperty("unknownAllocationMinor").GetInt64());
        Assert.Equal(50_000, report.GetProperty("correctionsMinor").GetInt64());
        Assert.Equal(130_000, report.GetProperty("netPaidMinor").GetInt64());
        Assert.Equal(80_000, report.GetProperty("netKnownPrincipalReductionMinor").GetInt64());
        Assert.Equal(920_000, report.GetProperty("remainingVerifiedPrincipalMinor").GetInt64());
        Assert.Equal(1_000_000 - report.GetProperty("netKnownPrincipalReductionMinor").GetInt64(), await Balance(client, debt));
        Assert.Equal(4, report.GetProperty("events").GetArrayLength());
        Assert.Equal(870_000, await Cash(client));
    }

    [Fact]
    public async Task OtherUsersCannotSeePaymentsReferencesOrReceipts()
    {
        using var owner = fixture.Client(Guid.NewGuid());
        var debt = await Loan(owner);
        var id = (await Read(await Write(owner, $"/debts/{debt}/payments", new { amountMinor = 10_000, allocationUnknown = true, reference = "SECRET-REF",
            receipt = new { fileName = "r.png", contentType = "image/png", data = Png } }))).GetProperty("id").GetGuid();
        using var other = fixture.Client(Guid.NewGuid());
        await Read(await Write(other, "/me", new { availableMinor = 0, bufferMinor = 0, plannedSavingsMinor = 0 }));
        foreach (var path in new[] { $"/api/v1/payments/{id}/receipt", $"/api/v1/debts/{debt}/payments", $"/api/v1/debts/{debt}/report" })
        {
            using var response = await other.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain("SECRET-REF", await response.Content.ReadAsStringAsync());
        }
        Assert.DoesNotContain("SECRET-REF", await other.GetStringAsync("/api/v1/payments"));
    }

    [Theory]
    [InlineData("image/png", new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 })]
    [InlineData("image/gif", new byte[] { 0x47, 0x49, 0x46, 0x38 })]
    [InlineData("image/jpeg", new byte[0])]
    public async Task InvalidReceiptChangesNothing(string type, byte[] data)
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client);
        using var response = await Write(client, $"/debts/{debt}/payments", new { amountMinor = 10_000, principalMinor = 10_000,
            receipt = new { fileName = "x", contentType = type, data } });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(500_000, await Cash(client));
        Assert.Equal(1_000_000, await Balance(client, debt));
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debt}/payments")).GetProperty("payments").GetArrayLength());
    }

    [Fact]
    public async Task OverpaymentAndFutureDatesAreRejected()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await Loan(client, cash: 5_000_000, balance: 100_000);
        using var tooMuch = await Write(client, $"/debts/{debt}/payments", new { amountMinor = 200_000, principalMinor = 200_000 });
        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        using var future = await Write(client, $"/debts/{debt}/payments", new { amountMinor = 1_000, actualOn = Day(1), allocationUnknown = true });
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        using var mismatch = await Write(client, $"/debts/{debt}/payments", new { amountMinor = 1_000, principalMinor = 500, interestMinor = 100 });
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        Assert.Equal(5_000_000, await Cash(client));
    }
}

// Receipts and card approval slips go through real Kestrel, which enforces the request body limit.
public sealed class ImageUploadLimitTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task ReceiptsNearTheTwoMegabyteLimitAreAcceptedButOtherLargeBodiesAreNot()
    {
        fixture.UseKestrel(0);
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await DebtPaymentTests.Loan(client);
        var image = new byte[1_900_000];
        DebtPaymentTests.Png.CopyTo(image, 0);
        using var accepted = await DebtPaymentTests.Write(client, $"/debts/{debt}/payments", new { amountMinor = 10_000, allocationUnknown = true,
            receipt = new { fileName = "big.png", contentType = "image/png", data = image } });
        Assert.True(accepted.IsSuccessStatusCode, await accepted.Content.ReadAsStringAsync());

        var card = await DebtPaymentTests.Write(client, "/cards", new { name = "Credit", institution = "Test", kind = "Credit",
            period = "StatementCycle", cutoffDay = 15, dueDay = 5, capMinor = 2_000_000, warningPercent = 80 });
        Assert.True(card.IsSuccessStatusCode, await card.Content.ReadAsStringAsync());
        var cardId = (await card.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var slip = new byte[500_000]; slip[0] = 0xFF; slip[1] = 0xD8; slip[2] = 0xFF;
        using var entry = await DebtPaymentTests.Write(client, $"/cards/{cardId}/entries", new { kind = "Purchase", amountMinor = 1_000,
            actualOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime),
            paymentPlan = "OneTime", approvalSlip = new { fileName = "slip.jpg", contentType = "image/jpeg", data = slip } });
        Assert.True(entry.IsSuccessStatusCode, await entry.Content.ReadAsStringAsync());

        using var tooBig = await DebtPaymentTests.Write(client, "/expenses", new { name = new string('x', 40_000), amountMinor = 1_000,
            firstOn = "2030-01-01", frequency = "Once", essential = true });
        Assert.False(tooBig.IsSuccessStatusCode);
    }
}
