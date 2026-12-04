using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Application.Cards;
using Budgee.Domain.Cards;

namespace Budgee.Tests;

public sealed class CardWindowTests
{
    [Theory]
    [InlineData(2027, 2, 28, 2027, 2, 1, 2027, 2, 28)]
    [InlineData(2027, 3, 1, 2027, 3, 1, 2027, 3, 31)]
    [InlineData(2026, 12, 31, 2026, 12, 1, 2026, 12, 31)]
    public void MonthEndCutoffKeepsClosingDayInCurrentCycle(int year, int month, int day,
        int startYear, int startMonth, int startDay, int endYear, int endMonth, int endDay)
    {
        var card = new Card { Kind = CardKind.Credit, Period = CardPeriod.StatementCycle, CutoffDay = 31 };
        var window = CardService.Window(card, new(year, month, day));
        Assert.Equal(new DateOnly(startYear, startMonth, startDay), window.Start);
        Assert.Equal(new DateOnly(endYear, endMonth, endDay), window.End);
    }

    [Fact]
    public void DayAfterCutoffStartsNextCycleAcrossYear()
    {
        var card = new Card { Period = CardPeriod.StatementCycle, CutoffDay = 15 };
        var window = CardService.Window(card, new DateOnly(2027, 1, 16));
        Assert.Equal(new DateOnly(2027, 1, 16), window.Start);
        Assert.Equal(new DateOnly(2027, 2, 15), window.End);
    }
}

public sealed class CardApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object input, Guid? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(input) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return await client.SendAsync(request);
    }
    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static string Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime).ToString("yyyy-MM-dd");

    [Fact]
    public async Task DebitActivityReconcilesWalletOnceAndIsTenantPrivate()
    {
        using var owner = fixture.Client(Guid.NewGuid()); using var stranger = fixture.Client(Guid.NewGuid());
        await Read(await Write(owner, "/me", new { availableMinor = 10000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        await Read(await Write(stranger, "/me", new { availableMinor = 10000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var card = await Read(await Write(owner, "/cards", new { name = "Daily debit", institution = "Test", kind = "Debit",
            period = "Monthly", capMinor = 5000, warningPercent = 80 }));
        var id = card.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/cards/{id}/entries")).StatusCode);
        var key = Guid.NewGuid();
        var entry = await Read(await Write(owner, $"/cards/{id}/entries", new { kind = "Purchase", amountMinor = 4500, actualOn = Today }, key));
        var repeat = await Read(await Write(owner, $"/cards/{id}/entries", new { kind = "Purchase", amountMinor = 4500, actualOn = Today }, key));
        Assert.Equal(entry.GetProperty("id").GetGuid(), repeat.GetProperty("id").GetGuid());
        Assert.Equal(5500, (await owner.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var summaries = await owner.GetFromJsonAsync<JsonElement>("/api/v1/cards");
        Assert.Equal(4500, summaries[0].GetProperty("spentMinor").GetInt64());
        Assert.Equal("near", summaries[0].GetProperty("warning").GetString());
        Assert.Empty((await stranger.GetFromJsonAsync<JsonElement>("/api/v1/cards")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await Write(stranger, $"/card-entries/{entry.GetProperty("id").GetGuid()}/correct", new { reason = "Not mine" })).StatusCode);
        await Read(await Write(owner, $"/card-entries/{entry.GetProperty("id").GetGuid()}/correct", new { reason = "Duplicate charge" }));
        Assert.Equal(10000, (await owner.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
    }

    [Fact]
    public async Task CreditPaymentLinkNeverDeductsWalletTwice()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 10000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var debt = await Read(await Write(client, "/debts", new { name = "Credit", balanceMinor = 5000, minimumMinor = 1000,
            annualRateBps = 0, dueOn = Today, type = "CreditCard", frequency = "Once" }));
        var card = await Read(await Write(client, "/cards", new { name = "Credit", institution = "Test", kind = "Credit",
            debtId = debt.GetProperty("id").GetGuid(), period = "StatementCycle", cutoffDay = 15, dueDay = 5,
            capMinor = 2000, warningPercent = 80 }));
        var id = card.GetProperty("id").GetGuid();
        await Read(await Write(client, $"/cards/{id}/entries", new { kind = "Purchase", amountMinor = 1000, actualOn = Today }));
        Assert.Equal(6000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("balanceMinor").GetInt64());
        Assert.Equal(10000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Read(await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 500, principalMinor = 500, actualOn = Today }));
        var paymentId = payment.GetProperty("id").GetGuid();
        await Read(await Write(client, $"/cards/{id}/entries", new { kind = "CreditPayment", amountMinor = 500,
            actualOn = Today, paymentId }));
        Assert.Equal(9500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(5500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("balanceMinor").GetInt64());
    }

    [Fact]
    public async Task DebitPurchaseCanLinkAnExistingExpensePaymentWithoutSecondCashDeduction()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 10000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        await Read(await Write(client, "/expenses", new { name = "Groceries", amountMinor = 2000,
            firstOn = Today, frequency = "Once", essential = true }));
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Read(await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 2000, actualOn = Today }));
        var card = await Read(await Write(client, "/cards", new { name = "Debit", institution = "Test", kind = "Debit",
            period = "Weekly", capMinor = 5000, warningPercent = 80 }));
        var id = card.GetProperty("id").GetGuid();
        await Read(await Write(client, $"/cards/{id}/entries", new { kind = "Purchase", amountMinor = 2000,
            actualOn = Today, paymentId = payment.GetProperty("id").GetGuid() }));
        Assert.Equal(8000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(2000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/cards"))[0].GetProperty("spentMinor").GetInt64());
    }
}
