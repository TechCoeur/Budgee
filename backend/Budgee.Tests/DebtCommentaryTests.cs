using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Application.Planning;
namespace Budgee.Tests;

// BG-57: optional, consent-gated AI commentary on the debt payment report. The AI client is a fake.
public sealed class DebtCommentaryTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static string Day(int days) => Today.AddDays(days).ToString("yyyy-MM-dd");
    private static Task<HttpResponseMessage> Write(HttpClient client, string path, object body) => DebtPaymentTests.Write(client, path, body);
    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static async Task<string> Code(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString()!;
    private static Task<HttpResponseMessage> Ask(HttpClient client, Guid debt) =>
        Write(client, $"/debts/{debt}/report/commentary", new { from = Day(-1), to = Day(0) });
    private static async Task OptIn(HttpClient client) =>
        await Read(await Write(client, "/ai/consent", new { consentVersion = DebtCommentaryService.ConsentVersion }));

    [Fact]
    public async Task WithoutConsentNothingIsSentAndTheReportStillWorks()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await DebtPaymentTests.Loan(client);
        var before = fixture.Ai.Calls.Count;

        var status = await client.GetFromJsonAsync<JsonElement>("/api/v1/ai/commentary");
        Assert.True(status.GetProperty("available").GetBoolean());
        Assert.False(status.GetProperty("enabled").GetBoolean());
        Assert.Contains("Anthropic", status.GetProperty("wording").GetString());

        using var refused = await Ask(client, debt);
        Assert.Equal((HttpStatusCode)428, refused.StatusCode);
        Assert.Equal("AI_CONSENT_REQUIRED", await Code(refused));
        Assert.Equal(before, fixture.Ai.Calls.Count);
        var report = await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debt}/report");
        Assert.Equal(debt, report.GetProperty("debtId").GetGuid());

        // An outdated consent version is rejected.
        using var stale = await Write(client, "/ai/consent", new { consentVersion = "old" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task CommentaryIsGroundedInReportFiguresAndSharesNoIdentifiers()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await DebtPaymentTests.Loan(client);
        await Read(await Write(client, $"/debts/{debt}/payments", new { amountMinor = 100_000, actualOn = Day(0), principalMinor = 80_000,
            interestMinor = 20_000, reference = "OR-SECRET-777", receipt = new { fileName = "receipt.png", contentType = "image/png", data = DebtPaymentTests.Png } }));
        var reversed = (await Read(await Write(client, $"/debts/{debt}/payments", new { amountMinor = 30_000, actualOn = Day(-1), principalMinor = 30_000 })))
            .GetProperty("id").GetGuid();
        await Read(await Write(client, $"/payments/{reversed}/reverse", new { reason = "Typed private note" }));
        await Read(await Write(client, $"/debts/{debt}/payments", new { amountMinor = 25_000, actualOn = Day(0), allocationUnknown = true }));
        await OptIn(client);

        var result = await Read(await Ask(client, debt));
        Assert.Equal("You paid steadily this month.", result.GetProperty("text").GetString());
        Assert.False(result.GetProperty("declined").GetBoolean());
        Assert.Equal(Day(-2), result.GetProperty("comparisonTo").GetString());
        var (system, user) = fixture.Ai.Calls.Last();
        Assert.Contains("Never promise or predict a payoff date", system);

        // Figures reconcile with the deterministic report and are exactly what the user is shown as shared.
        var shared = result.GetProperty("sharedFigures").GetString()!;
        Assert.Contains(shared, user);
        var figures = JsonDocument.Parse(shared).RootElement;
        var period = figures.GetProperty("reportPeriod");
        Assert.Equal("1,550.00", period.GetProperty("totalPaidPhp").GetString());
        Assert.Equal("300.00", period.GetProperty("correctedOrReversedPhp").GetString());
        Assert.Equal("250.00", period.GetProperty("paidWithUnknownSplitPhp").GetString());
        Assert.Contains(period.GetProperty("events").EnumerateArray(), e => e.GetProperty("kind").GetString() == "reversal");
        Assert.Contains(period.GetProperty("uncertainties").EnumerateArray(), u => u.GetString()!.Contains("unknown principal"));
        Assert.Equal("Loan", figures.GetProperty("debtType").GetString());

        // No names, ids, references, receipts or typed notes leave Budgee.
        Assert.DoesNotContain("OR-SECRET-777", user);
        Assert.DoesNotContain("Typed private note", user);
        Assert.DoesNotContain("receipt.png", user);
        Assert.DoesNotContain(debt.ToString(), user);
        Assert.DoesNotContain(reversed.ToString(), user);

        // Opting out stops further requests.
        await Read(await Write(client, "/ai/consent/withdraw", new { }));
        var count = fixture.Ai.Calls.Count;
        using var after = await Ask(client, debt);
        Assert.Equal((HttpStatusCode)428, after.StatusCode);
        Assert.Equal(count, fixture.Ai.Calls.Count);
        var status = await client.GetFromJsonAsync<JsonElement>("/api/v1/ai/commentary");
        Assert.False(status.GetProperty("enabled").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("consent").GetProperty("withdrawnAt").ValueKind);
    }

    [Fact]
    public async Task DailyLimitDeclinesAndUnavailableProvider()
    {
        using var client = fixture.Client(Guid.NewGuid());
        var debt = await DebtPaymentTests.Loan(client);
        await OptIn(client);
        for (var i = 0; i < DebtCommentaryService.DailyLimit; i++) await Read(await Ask(client, debt));
        using var limited = await Ask(client, debt);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("AI_LIMIT_REACHED", await Code(limited));

        using var other = fixture.Client(Guid.NewGuid());
        var otherDebt = await DebtPaymentTests.Loan(other);
        await OptIn(other);
        fixture.Ai.Refuse = true;
        try
        {
            var declined = await Read(await Ask(other, otherDebt));
            Assert.True(declined.GetProperty("declined").GetBoolean());
            Assert.Equal(JsonValueKind.Null, declined.GetProperty("text").ValueKind);
        }
        finally { fixture.Ai.Refuse = false; }

        fixture.Ai.Configured = false;
        try
        {
            var count = fixture.Ai.Calls.Count;
            Assert.False((await other.GetFromJsonAsync<JsonElement>("/api/v1/ai/commentary")).GetProperty("available").GetBoolean());
            using var unavailable = await Ask(other, otherDebt);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.Equal(count, fixture.Ai.Calls.Count);
        }
        finally { fixture.Ai.Configured = true; }
    }
}
