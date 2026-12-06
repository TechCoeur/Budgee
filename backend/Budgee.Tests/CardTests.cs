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

    [Fact]
    public void WeeklyBudgetStartsOnMondayEvenForSunday()
    {
        var card = new Card { Kind = CardKind.Debit, Period = CardPeriod.Weekly };
        Assert.Equal((new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6)),
            CardService.Window(card, new DateOnly(2026, 12, 6)));
    }

    [Fact]
    public void OneTimePurchaseIsDueAfterItsStatementCloses()
    {
        var card = new Card { Kind = CardKind.Credit, Period = CardPeriod.StatementCycle, CutoffDay = 15, DueDay = 5 };
        var entry = new CardEntry { AmountMinor = 150000, ActualOn = new(2027, 1, 10) };
        Assert.Equal([(new DateOnly(2027, 2, 5), 150000L, "statement")], CardService.PlanDues(card, entry));
        var afterCutoff = new CardEntry { AmountMinor = 1, ActualOn = new(2027, 1, 16) };
        Assert.Equal(new DateOnly(2027, 3, 5), Assert.Single(CardService.PlanDues(card, afterCutoff)).DueOn);
    }

    [Fact]
    public void ExistingBalanceIsDueOnTheNextDueDayNotAfterTheNextStatement()
    {
        var card = new Card { Kind = CardKind.Credit, Period = CardPeriod.StatementCycle, CutoffDay = 15, DueDay = 5 };
        var beforeDue = new CardEntry { Kind = CardEntryKind.ExistingBalance, AmountMinor = 500000, ActualOn = new(2027, 1, 3) };
        Assert.Equal([(new DateOnly(2027, 1, 5), 500000L, "statement")], CardService.PlanDues(card, beforeDue));
        var onDue = new CardEntry { Kind = CardEntryKind.ExistingBalance, AmountMinor = 1, ActualOn = new(2027, 1, 5) };
        Assert.Equal(new DateOnly(2027, 1, 5), Assert.Single(CardService.PlanDues(card, onDue)).DueOn);
        var payoff = new CardEntry { Kind = CardEntryKind.ExistingBalance, AmountMinor = 300000, ActualOn = new(2027, 1, 20),
            PaymentPlan = CardPaymentPlan.Installments, InstallmentMonths = 3 };
        var dues = CardService.PlanDues(card, payoff);
        Assert.Equal([new DateOnly(2027, 2, 5), new DateOnly(2027, 3, 5), new DateOnly(2027, 4, 5)], dues.Select(d => d.DueOn));
        Assert.Equal(300000, dues.Sum(d => d.AmountMinor));
    }

    [Fact]
    public void InstallmentsIncludeInterestAndKeepEveryCentavo()
    {
        var card = new Card { Kind = CardKind.Credit, Period = CardPeriod.StatementCycle, CutoffDay = 31, DueDay = 20 };
        var entry = new CardEntry { AmountMinor = 100000, ActualOn = new(2027, 11, 30),
            PaymentPlan = CardPaymentPlan.Installments, InstallmentMonths = 3, ExpectedInterestRateBps = 100 };
        var dues = CardService.PlanDues(card, entry);
        Assert.Equal([new DateOnly(2027, 12, 20), new DateOnly(2028, 1, 20), new DateOnly(2028, 2, 20)], dues.Select(d => d.DueOn));
        Assert.Equal([34334L, 34333L, 34333L], dues.Select(d => d.AmountMinor));
        Assert.Equal(103000, dues.Sum(d => d.AmountMinor));
        var flat = new CardEntry { AmountMinor = 100000, ActualOn = new(2027, 11, 30),
            PaymentPlan = CardPaymentPlan.Installments, InstallmentMonths = 4, ExpectedInterestMinor = 2000 };
        Assert.Equal(102000, CardService.PlanDues(card, flat).Sum(d => d.AmountMinor));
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
    private static async Task<JsonElement> Cards(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>("/api/v1/cards");
    private static async Task<JsonElement> Wallet(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
    private static async Task<JsonElement> SetupDebit(HttpClient client, string name, long cap = 10000, int threshold = 80)
        => await Read(await Write(client, "/cards", new { name, institution = "Test", kind = "Debit",
            period = "Monthly", capMinor = cap, warningPercent = threshold }));

    [Fact]
    public async Task InstallmentPurchaseKeepsPrivateSlipAndOptionalInterest()
    {
        using var owner = fixture.Client(Guid.NewGuid()); using var stranger = fixture.Client(Guid.NewGuid());
        await Read(await Write(owner, "/me", new { availableMinor = 10000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var card = await Read(await Write(owner, "/cards", new { name = "Credit", institution = "Test", kind = "Credit",
            period = "StatementCycle", cutoffDay = 15, dueDay = 5, capMinor = 20000, warningPercent = 80 }));
        var cardId = card.GetProperty("id").GetGuid();
        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        var input = new { kind = "Purchase", amountMinor = 12000, actualOn = Today, merchant = "Shop",
            itemReference = "Receipt 42", paymentPlan = "Installments", installmentMonths = 6,
            expectedInterestRateBps = 0, note = "Six months interest free",
            approvalSlip = new { fileName = "slip.jpg", contentType = "image/jpeg", data = bytes } };
        var key = Guid.NewGuid();
        var entry = await Read(await Write(owner, $"/cards/{cardId}/entries", input, key));
        Assert.Equal(entry.GetProperty("id").GetGuid(), (await Read(await Write(owner, $"/cards/{cardId}/entries", input, key))).GetProperty("id").GetGuid());
        Assert.Equal("Receipt 42", entry.GetProperty("itemReference").GetString());
        Assert.Equal("Installments", entry.GetProperty("paymentPlan").GetString());
        Assert.Equal(6, entry.GetProperty("installmentMonths").GetInt32());
        Assert.True(entry.GetProperty("hasApprovalSlip").GetBoolean());
        Assert.False(entry.TryGetProperty("data", out _));
        var path = $"/api/v1/card-entries/{entry.GetProperty("id").GetGuid()}/approval-slip";
        var slip = await owner.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(Convert.ToBase64String(bytes), slip.GetProperty("data").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
        var invalid = await Write(owner, $"/cards/{cardId}/entries", new { kind = "Purchase", amountMinor = 100,
            actualOn = Today, paymentPlan = "Installments", installmentMonths = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task ExistingBalanceRaisesDebtAndSchedulesPayoffWithoutSpendingOrCash()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 10000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var card = await Read(await Write(client, "/cards", new { name = "Old card", institution = "Test", kind = "Credit",
            period = "StatementCycle", cutoffDay = 15, dueDay = 5, capMinor = 20000, warningPercent = 80 }));
        var cardId = card.GetProperty("id").GetGuid();
        var entry = await Read(await Write(client, $"/cards/{cardId}/entries", new { kind = "ExistingBalance",
            amountMinor = 60000, actualOn = Today, paymentPlan = "Installments", installmentMonths = 6,
            expectedInterestRateBps = 300, note = "Balance when added" }));
        Assert.Equal("ExistingBalance", entry.GetProperty("kind").GetString());
        var debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(60000, debt.GetProperty("balanceMinor").GetInt64());
        Assert.Equal(10000, (await Wallet(client)).GetProperty("availableMinor").GetInt64());
        Assert.Equal(0, (await Cards(client))[0].GetProperty("spentMinor").GetInt64());
        var dues = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .Where(o => o.GetProperty("debtId").GetGuid() == card.GetProperty("debtId").GetGuid()).ToList();
        Assert.InRange(dues.Count, 5, 6);
        Assert.All(dues, d => Assert.Contains("existing balance", d.GetProperty("name").GetString()));
        Assert.All(dues, d => Assert.Equal(5, DateOnly.Parse(d.GetProperty("dueOn").GetString()!).Day));

        var withMerchant = await Write(client, $"/cards/{cardId}/entries", new { kind = "ExistingBalance",
            amountMinor = 100, actualOn = Today, merchant = "Shop" });
        Assert.Equal(HttpStatusCode.BadRequest, withMerchant.StatusCode);
        var debit = await SetupDebit(client, "Debit for existing");
        var onDebit = await Write(client, $"/cards/{debit.GetProperty("id").GetGuid()}/entries", new { kind = "ExistingBalance",
            amountMinor = 100, actualOn = Today });
        Assert.False(onDebit.IsSuccessStatusCode);

        await Read(await Write(client, $"/card-entries/{entry.GetProperty("id").GetGuid()}/correct", new { reason = "Wrong card" }));
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("balanceMinor").GetInt64());
        Assert.DoesNotContain((await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray(),
            o => o.GetProperty("debtId").ValueKind != JsonValueKind.Null &&
                 o.GetProperty("debtId").GetGuid() == card.GetProperty("debtId").GetGuid() && !o.GetProperty("isCancelled").GetBoolean());
    }

    [Fact]
    public async Task CreditCardCreatesLinkedZeroBalanceDebtExactlyOnce()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 10000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var input = new { name = "Everyday credit", institution = "Test", kind = "Credit",
            period = "StatementCycle", cutoffDay = 15, dueDay = 5, capMinor = 20000,
            creditLimitMinor = 50000, warningPercent = 80 };
        var key = Guid.NewGuid();
        var card = await Read(await Write(client, "/cards", input, key));
        var retry = await Read(await Write(client, "/cards", input, key));
        Assert.Equal(card.GetProperty("id").GetGuid(), retry.GetProperty("id").GetGuid());
        var debtId = card.GetProperty("debtId").GetGuid();
        var debts = await client.GetFromJsonAsync<JsonElement>("/api/v1/debts");
        Assert.Single(debts.EnumerateArray());
        Assert.Equal(debtId, debts[0].GetProperty("id").GetGuid());
        Assert.Equal("CreditCard", debts[0].GetProperty("type").GetString());
        Assert.Equal(0, debts[0].GetProperty("balanceMinor").GetInt64());
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray());
        await Read(await Write(client, $"/cards/{card.GetProperty("id").GetGuid()}/entries",
            new { kind = "Purchase", amountMinor = 1500, actualOn = Today }));
        var updatedDebt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(1500, updatedDebt.GetProperty("balanceMinor").GetInt64());
    }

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
            capMinor = 2000, creditLimitMinor = 10000, warningPercent = 80 }));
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
        var summary = (await Cards(client))[0];
        Assert.Equal(4500, summary.GetProperty("availableCreditMinor").GetInt64());
        Assert.Equal(1000, summary.GetProperty("spentMinor").GetInt64());
        Assert.Equal(Today, summary.GetProperty("nextPaymentDueOn").GetString());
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
        var linked = await Read(await Write(client, $"/cards/{id}/entries", new { kind = "Purchase", amountMinor = 2000,
            actualOn = Today, paymentId = payment.GetProperty("id").GetGuid() }));
        Assert.Equal(8000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(2000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/cards"))[0].GetProperty("spentMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client,
            $"/card-entries/{linked.GetProperty("id").GetGuid()}/correct", new { reason = "Correct expense instead" })).StatusCode);
        await Read(await Write(client, $"/payments/{payment.GetProperty("id").GetGuid()}/reverse",
            new { reason = "Expense payment entered in error" }));
        Assert.Equal(10000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/cards"))[0].GetProperty("spentMinor").GetInt64());
    }

    [Fact]
    public async Task RefundAndCorrectionRecalculateWarningWithoutChangingAnotherCard()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 30000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var first = (await SetupDebit(client, "Daily")).GetProperty("id").GetGuid();
        var second = (await SetupDebit(client, "Backup")).GetProperty("id").GetGuid();
        var purchase = await Read(await Write(client, $"/cards/{first}/entries",
            new { kind = "Purchase", amountMinor = 8000, actualOn = Today }));
        var summaries = await Cards(client);
        Assert.Equal("near", summaries.EnumerateArray().Single(x => x.GetProperty("card").GetProperty("id").GetGuid() == first)
            .GetProperty("warning").GetString());
        Assert.Equal("ok", summaries.EnumerateArray().Single(x => x.GetProperty("card").GetProperty("id").GetGuid() == second)
            .GetProperty("warning").GetString());
        var purchaseId = purchase.GetProperty("id").GetGuid();
        var refund = await Read(await Write(client, $"/cards/{first}/entries",
            new { kind = "Refund", amountMinor = 2000, actualOn = Today, originalEntryId = purchaseId }));
        Assert.Equal(24000, (await Wallet(client)).GetProperty("availableMinor").GetInt64());
        Assert.Equal("ok", (await Cards(client)).EnumerateArray().Single(x => x.GetProperty("card").GetProperty("id").GetGuid() == first)
            .GetProperty("warning").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/card-entries/{purchaseId}/correct",
            new { reason = "Reverse purchase" })).StatusCode);
        await Read(await Write(client, $"/card-entries/{refund.GetProperty("id").GetGuid()}/correct",
            new { reason = "Refund entered twice" }));
        Assert.Equal(22000, (await Wallet(client)).GetProperty("availableMinor").GetInt64());
        Assert.Equal("near", (await Cards(client)).EnumerateArray().Single(x => x.GetProperty("card").GetProperty("id").GetGuid() == first)
            .GetProperty("warning").GetString());
        await Read(await Write(client, $"/card-entries/{purchaseId}/correct",
            new { reason = "Purchase entered twice" }));
        Assert.Equal(30000, (await Wallet(client)).GetProperty("availableMinor").GetInt64());
        Assert.Equal(0, (await Cards(client)).EnumerateArray().Single(x => x.GetProperty("card").GetProperty("id").GetGuid() == first)
            .GetProperty("spentMinor").GetInt64());
    }

    [Fact]
    public async Task CapStateIsPerCardAndAlwaysVisibleWhenEarlyWarningsAreOff()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 40000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var first = await Read(await Write(client, "/cards", new { name = "First", institution = "Test", kind = "Debit",
            period = "Monthly", capMinor = 10000, warningPercent = 80, alertsEnabled = false }));
        var second = await SetupDebit(client, "Second");
        var firstId = first.GetProperty("id").GetGuid();
        await Read(await Write(client, $"/cards/{firstId}/entries",
            new { kind = "Purchase", amountMinor = 8000, actualOn = Today }));
        Assert.Equal("ok", (await Cards(client)).EnumerateArray().Single(x => x.GetProperty("card").GetProperty("id").GetGuid() == firstId)
            .GetProperty("warning").GetString());
        await Read(await Write(client, $"/cards/{firstId}/entries",
            new { kind = "Purchase", amountMinor = 2000, actualOn = Today }));
        var state = await Cards(client);
        Assert.Equal("limit", state.EnumerateArray().Single(x => x.GetProperty("card").GetProperty("id").GetGuid() == firstId)
            .GetProperty("warning").GetString());
        Assert.Equal("ok", state.EnumerateArray().Single(x => x.GetProperty("card").GetProperty("id").GetGuid() == second.GetProperty("id").GetGuid())
            .GetProperty("warning").GetString());
        Assert.Equal(30000, state[0].GetProperty("recordedCashMinor").GetInt64());
        Assert.Equal(30000, state[1].GetProperty("recordedCashMinor").GetInt64());
    }

    [Fact]
    public async Task DebitSafeToSpendProtectsEssentialsAndRejectsFutureIncome()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 10000, bufferMinor = 1000, plannedSavingsMinor = 0 }));
        await SetupDebit(client, "Daily");
        await Read(await Write(client, "/expenses", new { name = "Rent", amountMinor = 3000,
            firstOn = Today, frequency = "Once", essential = true }));
        var tomorrow = DateOnly.Parse(Today).AddDays(1).ToString("yyyy-MM-dd");
        await Read(await Write(client, "/income-sources", new { name = "Payday", amountMinor = 100000,
            firstOn = tomorrow, frequency = "Once" }));
        var summary = (await Cards(client))[0];
        Assert.Equal(10000, summary.GetProperty("recordedCashMinor").GetInt64());
        Assert.Equal(6000, summary.GetProperty("safeToSpendMinor").GetInt64());
    }

    [Fact]
    public async Task InvalidCardSetupAndExcessRefundDoNotMutateFinancialFacts()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 10000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, "/cards", new { name = "Unsafe", institution = "Test",
            lastFour = "1234567890123456", kind = "Debit", period = "Monthly", capMinor = 1000 })).StatusCode);
        var card = await SetupDebit(client, "Safe");
        var id = card.GetProperty("id").GetGuid();
        var purchase = await Read(await Write(client, $"/cards/{id}/entries",
            new { kind = "Purchase", amountMinor = 1000, actualOn = Today }));
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/cards/{id}/entries",
            new { kind = "Refund", amountMinor = 1001, actualOn = Today,
                originalEntryId = purchase.GetProperty("id").GetGuid() })).StatusCode);
        Assert.Equal(9000, (await Wallet(client)).GetProperty("availableMinor").GetInt64());
        Assert.Equal(1000, (await Cards(client))[0].GetProperty("spentMinor").GetInt64());
        var export = await client.GetFromJsonAsync<JsonElement>("/api/v1/me/export");
        Assert.Equal(id, export.GetProperty("cards")[0].GetProperty("id").GetGuid());
        Assert.Single(export.GetProperty("cardEntries").EnumerateArray());
    }

    private static async Task<List<JsonElement>> Dues(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .Where(o => o.GetProperty("category").GetString() == "Credit card").ToList();

    [Fact]
    public async Task CreditPurchasesBecomeCardDuesAndSpendingHistory()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 100000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var card = await Read(await Write(client, "/cards", new { name = "Visa", institution = "Test", kind = "Credit",
            period = "StatementCycle", cutoffDay = 28, dueDay = 10, capMinor = 500000, warningPercent = 80 }));
        var cardId = card.GetProperty("id").GetGuid(); var debtId = card.GetProperty("debtId").GetGuid();
        var model = new Card { Kind = CardKind.Credit, Period = CardPeriod.StatementCycle, CutoffDay = 28, DueDay = 10 };
        var firstDue = CardService.StatementDue(model, CardService.Window(model, DateOnly.Parse(Today)).End);

        var key = Guid.NewGuid();
        var oneTime = new { kind = "Purchase", amountMinor = 250000, actualOn = Today, merchant = "Grocer" };
        var purchase = await Read(await Write(client, $"/cards/{cardId}/entries", oneTime, key));
        await Read(await Write(client, $"/cards/{cardId}/entries", oneTime, key));
        var due = Assert.Single(await Dues(client));
        Assert.Equal(250000, due.GetProperty("amountMinor").GetInt64());
        Assert.Equal(debtId, due.GetProperty("debtId").GetGuid());
        Assert.Equal("DebtMinimum", due.GetProperty("kind").GetString());
        Assert.Equal(firstDue.ToString("yyyy-MM-dd"), due.GetProperty("dueOn").GetString());
        Assert.Equal("Visa: Grocer (statement)", due.GetProperty("name").GetString());
        Assert.Equal(firstDue.ToString("yyyy-MM-dd"), (await Cards(client))[0].GetProperty("nextPaymentDueOn").GetString());
        if (firstDue <= DateOnly.Parse(Today).AddDays(90))
        {
            var plan = await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={firstDue:yyyy-MM-dd}");
            Assert.Contains(plan.GetProperty("shortages").EnumerateArray(),
                x => x.GetProperty("obligationId").GetGuid() == due.GetProperty("id").GetGuid());
        }

        await Read(await Write(client, $"/cards/{cardId}/entries", new { kind = "Refund", amountMinor = 50000, actualOn = Today,
            originalEntryId = purchase.GetProperty("id").GetGuid() }));
        Assert.Equal(200000, Assert.Single(await Dues(client)).GetProperty("amountMinor").GetInt64());

        await Read(await Write(client, $"/cards/{cardId}/entries", new { kind = "Purchase", amountMinor = 120000, actualOn = Today,
            merchant = "Phone shop", paymentPlan = "Installments", installmentMonths = 3, expectedInterestMinor = 3000 }));
        var dues = await Dues(client);
        Assert.Equal(4, dues.Count);
        var installments = dues.Where(d => d.GetProperty("name").GetString()!.StartsWith("Visa: Phone shop")).ToList();
        Assert.Equal(123000, installments.Sum(d => d.GetProperty("amountMinor").GetInt64()));
        Assert.Equal(firstDue.ToString("yyyy-MM-dd"), installments.Min(d => d.GetProperty("dueOn").GetString()));

        // Editing the debt's own minimum schedule leaves purchase dues alone.
        var put = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/debts/{debtId}/future")
        { Content = JsonContent.Create(new { minimumMinor = 1000, dueOn = Today, annualRateBps = (int?)null, type = "CreditCard", frequency = "Once" }) };
        put.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await client.SendAsync(put)).EnsureSuccessStatusCode();
        Assert.Equal(4, (await Dues(client)).Count(d => !d.GetProperty("isCancelled").GetBoolean()));

        var history = await client.GetFromJsonAsync<JsonElement>("/api/v1/card-entries");
        Assert.Equal(3, history.GetArrayLength());

        // Correcting a refund puts it back; correcting the purchase cancels its dues.
        var refundId = history.EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "Refund").GetProperty("id").GetGuid();
        await Read(await Write(client, $"/card-entries/{refundId}/correct", new { reason = "Refund declined" }));
        Assert.Equal(250000, (await Dues(client)).Single(d => d.GetProperty("name").GetString() == "Visa: Grocer (statement)")
            .GetProperty("amountMinor").GetInt64());
        await Read(await Write(client, $"/card-entries/{purchase.GetProperty("id").GetGuid()}/correct", new { reason = "Entered twice" }));
        Assert.True((await Dues(client)).Single(d => d.GetProperty("name").GetString() == "Visa: Grocer (statement)")
            .GetProperty("isCancelled").GetBoolean());
    }

    [Fact]
    public async Task PurchaseWithConfirmedDuePaymentCannotBeSilentlyCorrected()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Read(await Write(client, "/me", new { availableMinor = 100000, bufferMinor = 0, plannedSavingsMinor = 0 }));
        var card = await Read(await Write(client, "/cards", new { name = "Visa", institution = "Test", kind = "Credit",
            period = "StatementCycle", cutoffDay = 28, dueDay = 10, capMinor = 500000, warningPercent = 80 }));
        var purchase = await Read(await Write(client, $"/cards/{card.GetProperty("id").GetGuid()}/entries",
            new { kind = "Purchase", amountMinor = 5000, actualOn = Today }));
        var due = Assert.Single(await Dues(client));
        await Read(await Write(client, $"/obligations/{due.GetProperty("id").GetGuid()}/pay",
            new { amountMinor = 5000, principalMinor = 5000, interestMinor = 0, feesMinor = 0 }));
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("balanceMinor").GetInt64());
        var blocked = await Write(client, $"/card-entries/{purchase.GetProperty("id").GetGuid()}/correct", new { reason = "Mistake" });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
    }
}
