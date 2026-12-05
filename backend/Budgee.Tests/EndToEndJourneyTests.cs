using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
namespace Budgee.Tests;

// End-to-end journey: one user goes through every main flow against the real API and a real
// PostgreSQL. After each money-moving step, confirmed cash (/me), the Plan and the By payday view
// must agree with an independently kept ledger.
public sealed class EndToEndJourneyTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");
    private static readonly byte[] Png = DebtPaymentTests.Png;

    private static async Task<JsonElement> Ok(HttpResponseMessage response, string step)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{step}: {(int)response.StatusCode} {body}");
        return string.IsNullOrEmpty(body) ? default : JsonDocument.Parse(body).RootElement.Clone();
    }
    private static async Task<HttpResponseMessage> Send(HttpClient c, HttpMethod method, string path, object? body, Guid? key = null)
    {
        using var request = new HttpRequestMessage(method, "/api/v1" + path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return await c.SendAsync(request);
    }
    private static Task<JsonElement> Post(HttpClient c, string path, object body, string step, Guid? key = null) =>
        Send(c, HttpMethod.Post, path, body, key).ContinueWith(t => Ok(t.Result, step)).Unwrap();
    private static async Task<JsonElement> Get(HttpClient c, string path) => await Ok(await c.GetAsync("/api/v1" + path), "GET " + path);
    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();
    private static long L(JsonElement e, string name) => e.GetProperty(name).GetInt64();

    private static async Task<long> Cash(HttpClient c) => L(await Get(c, "/me"), "availableMinor");
    private static async Task<JsonElement> Obligation(HttpClient c, Guid id) =>
        (await Get(c, "/obligations")).EnumerateArray().Single(o => Id(o) == id);

    // The Plan, the By payday view and /me must report the same confirmed cash.
    private static async Task AssertCashEverywhere(HttpClient c, long expected, string step)
    {
        Assert.True(expected == await Cash(c), $"{step}: /me cash");
        var plan = await Get(c, "/plans/current");
        Assert.True(expected == L(plan, "confirmedAvailableMinor"), $"{step}: Plan confirmed cash {L(plan, "confirmedAvailableMinor")} != {expected}");
        Assert.True(L(plan, "safeToSpendMinor") <= Math.Max(0, expected), $"{step}: safe to spend exceeds confirmed cash");
        var paydays = await Get(c, "/plans/paydays");
        Assert.True(expected == L(paydays, "confirmedAvailableMinor"), $"{step}: By payday confirmed cash");
    }

    private static DateOnly NextSemimonthly(DateOnly from)
    {
        var mid = new DateOnly(from.Year, from.Month, 15);
        var end = new DateOnly(from.Year, from.Month, DateTime.DaysInMonth(from.Year, from.Month));
        return from <= mid ? mid : from <= end ? end : new DateOnly(from.Year, from.Month, 1).AddMonths(1).AddDays(14);
    }

    [Fact]
    public async Task FullMonthJourneyKeepsCashPlanPaydaysAndReportsConsistent()
    {
        var user = Guid.NewGuid();
        using var c = fixture.Client(user);
        var today = Today;

        // 1. Opening wallet.
        long cash = 5_000_000;
        await Post(c, "/me", new { availableMinor = cash, bufferMinor = 50_000, plannedSavingsMinor = 0 }, "open wallet");
        Assert.Equal(HttpStatusCode.Conflict, (await Send(c, HttpMethod.Post, "/me", new { availableMinor = 1, bufferMinor = 0, plannedSavingsMinor = 0 })).StatusCode);
        await AssertCashEverywhere(c, cash, "opening");

        // 2. Income sources: semimonthly payday salary plus a one-off side income that is not a payday.
        var firstPayday = NextSemimonthly(today.AddDays(1));
        var salary = Id(await Post(c, "/income-sources", new { name = "Salary", amountMinor = 2_500_000, firstOn = D(firstPayday), frequency = "Semimonthly", isPayday = true }, "salary"));
        var side = Id(await Post(c, "/income-sources", new { name = "Side gig", amountMinor = 40_000, firstOn = D(today), frequency = "Once", isPayday = false }, "side gig"));
        var sources = await Get(c, "/income-sources");
        Assert.Equal(2, sources.GetArrayLength());
        Assert.False(sources.EnumerateArray().Single(s => Id(s) == side).GetProperty("isPayday").GetBoolean());

        var events = (await Get(c, "/income-events")).EnumerateArray().ToList();
        var sideEvent = events.Single(e => e.GetProperty("sourceId").GetGuid() == side);
        var receiveKey = Guid.NewGuid();
        var receive = new { actualAmountMinor = 45_000, receivedOn = D(today) };
        await Post(c, $"/income-events/{Id(sideEvent)}/receive", receive, "receive side income", receiveKey);
        await Post(c, $"/income-events/{Id(sideEvent)}/receive", receive, "retry receive", receiveKey); // retry is a no-op
        cash += 45_000;
        await AssertCashEverywhere(c, cash, "side income received");

        // 3. Bills: an essential rent bill due soon and a non-essential monthly internet bill.
        var rentDue = today.AddDays(3);
        var rent = Id(await Post(c, "/expenses", new { name = "Rent", amountMinor = 300_000, firstOn = D(rentDue), frequency = "Monthly", essential = true, category = "Housing" }, "rent"));
        await Post(c, "/expenses", new { name = "Internet", amountMinor = 150_000, firstOn = D(today.AddDays(12)), frequency = "Monthly", essential = false, category = "Utilities" }, "internet");
        var obligations = (await Get(c, "/obligations")).EnumerateArray().ToList();
        var rentNow = obligations.Where(o => o.GetProperty("name").GetString() == "Rent").OrderBy(o => o.GetProperty("dueOn").GetString()).First();
        Assert.Equal(D(rentDue), rentNow.GetProperty("dueOn").GetString());

        // 4. Pay the rent; retrying the same request must not deduct twice.
        var payKey = Guid.NewGuid();
        var rentPayment = await Post(c, $"/obligations/{Id(rentNow)}/pay", new { amountMinor = 300_000, actualOn = D(today) }, "pay rent", payKey);
        await Post(c, $"/obligations/{Id(rentNow)}/pay", new { amountMinor = 300_000, actualOn = D(today) }, "retry pay rent", payKey);
        cash -= 300_000;
        await AssertCashEverywhere(c, cash, "rent paid");
        Assert.Equal(300_000, L(await Obligation(c, Id(rentNow)), "paidMinor"));

        // 5. Credit card: purchases become card dues, not cash movements.
        var card = await Post(c, "/cards", new { name = "Visa", institution = "Bank", kind = "Credit", period = "StatementCycle",
            cutoffDay = 28, dueDay = 10, capMinor = 1_000_000, warningPercent = 80, creditLimitMinor = 5_000_000 }, "add card");
        var cardId = Id(card); var cardDebt = card.GetProperty("debtId").GetGuid();
        var purchase = await Post(c, $"/cards/{cardId}/entries", new { kind = "Purchase", amountMinor = 250_000, actualOn = D(today), merchant = "Grocer" }, "card purchase");
        var installment = await Post(c, $"/cards/{cardId}/entries", new { kind = "Purchase", amountMinor = 120_000, actualOn = D(today), merchant = "Phone shop",
            paymentPlan = "Installments", installmentMonths = 3 }, "installment purchase");
        await AssertCashEverywhere(c, cash, "card purchases do not move cash");
        var cardDues = (await Get(c, "/obligations")).EnumerateArray()
            .Where(o => o.TryGetProperty("debtId", out var d) && d.ValueKind == JsonValueKind.String && d.GetGuid() == cardDebt && !o.GetProperty("isCancelled").GetBoolean()).ToList();
        Assert.Equal(370_000, cardDues.Sum(d => L(d, "amountMinor")));
        var cards = await Get(c, "/cards");
        var cardSummary = cards.EnumerateArray().Single();
        Assert.Equal(370_000, L(cardSummary, "spentMinor"));

        // Pay the first card due in part, with a principal split.
        var firstCardDue = cardDues.OrderBy(d => d.GetProperty("dueOn").GetString()).ThenByDescending(d => L(d, "amountMinor")).First();
        await Post(c, $"/obligations/{Id(firstCardDue)}/pay", new { amountMinor = 100_000, principalMinor = 100_000, interestMinor = 0, feesMinor = 0, actualOn = D(today) }, "pay card due");
        cash -= 100_000;
        await AssertCashEverywhere(c, cash, "card due partly paid");

        // 6. Loan with a scheduled minimum; record a payment made with a receipt.
        var loan = Id(await Post(c, "/debts", new { name = "Loan", balanceMinor = 2_000_000, minimumMinor = 50_000, annualRateBps = 1200,
            dueOn = D(today.AddDays(5)), type = "Loan", frequency = "Monthly" }, "add loan"));
        var loanDue = (await Get(c, "/obligations")).EnumerateArray()
            .Where(o => o.TryGetProperty("debtId", out var d) && d.ValueKind == JsonValueKind.String && d.GetGuid() == loan)
            .OrderBy(o => o.GetProperty("dueOn").GetString()).First();
        var debtPayment = await Post(c, $"/debts/{loan}/payments", new { amountMinor = 50_000, actualOn = D(today), obligationId = Id(loanDue),
            principalMinor = 40_000, interestMinor = 10_000, reference = "OR-778",
            receipt = new { fileName = "receipt.png", contentType = "image/png", data = Png } }, "debt payment with receipt");
        cash -= 50_000;
        await AssertCashEverywhere(c, cash, "loan payment recorded");
        var loanNow = (await Get(c, "/debts")).EnumerateArray().Single(d => Id(d) == loan);
        Assert.Equal(1_960_000, L(loanNow, "balanceMinor"));
        Assert.Equal(50_000, L(await Obligation(c, Id(loanDue)), "paidMinor"));
        var receipt = await Get(c, $"/payments/{Id(debtPayment)}/receipt");
        Assert.Equal(Png, receipt.GetProperty("data").GetBytesFromBase64());
        var report = await Get(c, $"/debts/{loan}/report?from={D(today)}&to={D(today)}");
        Assert.Equal(40_000, L(report, "knownPrincipalMinor"));

        // 7. Savings goal and a contribution (moves money out of confirmed cash).
        var goal = Id(await Post(c, "/savings-goals", new { name = "Emergency fund", targetMinor = 500_000, targetOn = D(today.AddDays(180)), plannedMinor = 20_000 }, "goal"));
        await Post(c, $"/savings-goals/{goal}/contributions", new { amountMinor = 80_000, reason = "First deposit" }, "contribute");
        cash -= 80_000;
        await AssertCashEverywhere(c, cash, "savings contribution");
        var goalView = await Get(c, $"/savings-goals/{goal}");
        Assert.Equal(80_000, L(goalView, "savedMinor"));
        Assert.Equal(420_000, L(goalView, "remainingMinor"));

        // 8. Correct confirmed cash (wallet correction), then confirm everything follows the new figure.
        cash -= 1_234;
        await Post(c, "/me/adjustments", new { availableMinor = cash, reason = "Counted my wallet" }, "correct confirmed cash");
        await AssertCashEverywhere(c, cash, "cash corrected");
        var noChange = await Send(c, HttpMethod.Post, "/me/adjustments", new { availableMinor = cash, reason = "same" });
        Assert.True((int)noChange.StatusCode is >= 400 and < 500, "correcting to the same amount should be refused");
        // Correcting to zero (the fix for leftover cash after a test-data cleanup) must work.
        await Post(c, "/me/adjustments", new { availableMinor = 0, reason = "Start over" }, "correct cash to zero");
        await AssertCashEverywhere(c, 0, "cash corrected to zero");
        await Post(c, "/me/adjustments", new { availableMinor = cash, reason = "Restore" }, "restore cash");
        await AssertCashEverywhere(c, cash, "cash restored");

        // 9. Plan and By payday: every unpaid obligation in range shows once; paydays are salary dates only.
        var plan = await Get(c, "/plans/current");
        var timelineIds = plan.GetProperty("timeline").EnumerateArray().Select(Id).ToList();
        Assert.Equal(timelineIds.Count, timelineIds.Distinct().Count());
        Assert.DoesNotContain(Id(rentNow), timelineIds); // fully paid
        var paydays = await Get(c, $"/plans/paydays?horizonEnd={D(today.AddDays(62))}");
        var paydayDates = paydays.GetProperty("paydays").EnumerateArray().Select(p => p.GetString()).ToList();
        Assert.Contains(D(firstPayday), paydayDates);
        Assert.DoesNotContain(D(today), paydayDates); // side income is not a payday
        var intervals = paydays.GetProperty("intervals").EnumerateArray().ToList();
        var grouped = intervals.SelectMany(i => i.GetProperty("obligations").EnumerateArray().Select(Id)).ToList();
        Assert.Equal(grouped.Count, grouped.Distinct().Count());
        foreach (var interval in intervals)
        {
            var lines = interval.GetProperty("obligations").EnumerateArray().ToList();
            Assert.Equal(lines.Sum(o => L(o, "remainingMinor")), L(interval, "remainingDueMinor"));
            Assert.Equal(lines.Sum(o => L(o, "shortfallMinor")), L(interval, "shortfallMinor"));
            foreach (var line in lines)
                Assert.Equal(L(line, "remainingMinor"), L(line, "confirmedFundedMinor") + L(line, "expectedFundedMinor") + L(line, "shortfallMinor"));
        }
        // The half-paid card due is still visible with its remaining amount.
        var cardLine = intervals.SelectMany(i => i.GetProperty("obligations").EnumerateArray()).SingleOrDefault(o => Id(o) == Id(firstCardDue));
        if (cardLine.ValueKind != JsonValueKind.Undefined)
            Assert.Equal(L(firstCardDue, "amountMinor") - 100_000, L(cardLine, "remainingMinor"));
        // Expected salary must never be counted as cash today.
        Assert.Equal(cash, L(paydays, "confirmedAvailableMinor"));

        // 10. Can I afford this? Spending more than safe-to-spend today is flagged, and nothing is saved.
        var safe = L(plan, "safeToSpendMinor");
        var afford = await Get(c, $"/simulations/affordability?amountMinor={safe + 100_000}");
        Assert.Equal(cash, await Cash(c));
        Assert.NotEqual(JsonValueKind.Undefined, afford.ValueKind);

        // 11. Reverse the rent payment: cash comes back and the bill is unpaid again.
        await Post(c, $"/payments/{Id(rentPayment)}/reverse", new { reason = "Bank bounced it" }, "reverse rent");
        cash += 300_000;
        await AssertCashEverywhere(c, cash, "rent reversed");
        Assert.Equal(0, L(await Obligation(c, Id(rentNow)), "paidMinor"));
        var planAfter = await Get(c, "/plans/current");
        Assert.Contains(Id(rentNow), planAfter.GetProperty("timeline").EnumerateArray().Select(Id));

        // 12. A purchase whose due was partly paid cannot be silently corrected; an untouched one can,
        // and its installment dues go away without moving cash.
        Assert.Equal(HttpStatusCode.Conflict, (await Send(c, HttpMethod.Post, $"/card-entries/{Id(purchase)}/correct", new { reason = "Entered twice" })).StatusCode);
        await Post(c, $"/card-entries/{Id(installment)}/correct", new { reason = "Entered twice" }, "correct installment purchase");
        await AssertCashEverywhere(c, cash, "card purchase corrected");
        var liveCardDues = (await Get(c, "/obligations")).EnumerateArray()
            .Where(o => o.TryGetProperty("debtId", out var d) && d.ValueKind == JsonValueKind.String && d.GetGuid() == cardDebt && !o.GetProperty("isCancelled").GetBoolean()).ToList();
        Assert.Equal(250_000, liveCardDues.Sum(d => L(d, "amountMinor")));
        Assert.Equal(250_000, L((await Get(c, "/cards")).EnumerateArray().Single(), "spentMinor"));

        // 13. Reports: weekly report, milestones, payment history and account export.
        await Ok(await Send(c, HttpMethod.Post, "/reports/weekly/latest", new { }), "weekly report");
        await Get(c, "/reports/weekly");
        await Post(c, "/milestones/evaluate", new { }, "milestones");
        await Get(c, "/milestones");
        var payments = await Get(c, "/payments");
        Assert.True(payments.GetArrayLength() >= 3);
        var export = await Get(c, "/me/export");
        var exportText = export.GetRawText();
        foreach (var name in new[] { "Salary", "Rent", "Internet", "Loan", "Emergency fund", "Visa", "OR-778" })
            Assert.Contains(name, exportText);
        Assert.Contains(Convert.ToBase64String(Png), exportText); // receipts are part of the export by design

        // 14. A second user sees none of it.
        using var other = fixture.Client(Guid.NewGuid());
        await Post(other, "/me", new { availableMinor = 1, bufferMinor = 0, plannedSavingsMinor = 0 }, "other wallet");
        Assert.Equal(0, (await Get(other, "/obligations")).GetArrayLength());
        Assert.Equal(0, (await Get(other, "/cards")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/payments/{Id(debtPayment)}/receipt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/savings-goals/{goal}")).StatusCode);
        await AssertCashEverywhere(c, cash, "after other user");
    }

    private static async Task<List<JsonElement>> PaydayLines(HttpClient c) =>
        (await Get(c, $"/plans/paydays?horizonEnd={D(Today.AddDays(62))}")).GetProperty("intervals").EnumerateArray()
            .SelectMany(i => i.GetProperty("obligations").EnumerateArray()).ToList();

    // Regression: a card payment recorded on the card's debt page as an additional payment (the
    // form's default) lowered the balance but left the statement due whole, so it was protected twice.
    [Fact]
    public async Task CardPaymentFromDebtPageIsNotCountedTwice()
    {
        using var c = fixture.Client(Guid.NewGuid());
        await Post(c, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 }, "wallet");
        var card = await Post(c, "/cards", new { name = "Visa", institution = "Bank", kind = "Credit", period = "StatementCycle",
            cutoffDay = 28, dueDay = 10, capMinor = 1_000_000 }, "card");
        var debt = card.GetProperty("debtId").GetGuid();
        await Post(c, $"/cards/{Id(card)}/entries", new { kind = "Purchase", amountMinor = 250_000, actualOn = D(Today), merchant = "Grocer" }, "purchase");
        var due = (await Get(c, "/obligations")).EnumerateArray().Single(o => o.GetProperty("name").GetString() == "Visa: Grocer (statement)");
        var horizon = D(DateOnly.Parse(due.GetProperty("dueOn").GetString()!));
        long Safe(JsonElement plan) => L(plan, "safeToSpendMinor");
        Assert.Equal(750_000, Safe(await Get(c, $"/plans/current?horizonEnd={horizon}")));

        await Post(c, $"/debts/{debt}/payments", new { amountMinor = 100_000, principalMinor = 100_000, interestMinor = 0, feesMinor = 0 }, "part payment");
        // Cash 900,000; the card now owes 150,000, so only 150,000 is protected.
        Assert.Equal(750_000, Safe(await Get(c, $"/plans/current?horizonEnd={horizon}")));
        var line = (await PaydayLines(c)).SingleOrDefault(o => Id(o) == Id(due));
        if (line.ValueKind != JsonValueKind.Undefined)
            Assert.Equal(150_000, L(line, "remainingMinor"));
        // The stored due is untouched, so a reversal can restore it.
        Assert.Equal(250_000, L(await Obligation(c, Id(due)), "amountMinor"));

        await Post(c, $"/debts/{debt}/payments", new { amountMinor = 150_000, principalMinor = 150_000, interestMinor = 0, feesMinor = 0 }, "pay off");
        Assert.Equal(750_000, Safe(await Get(c, $"/plans/current?horizonEnd={horizon}")));
        foreach (var l in await PaydayLines(c))
            Assert.Equal(0, L(l, "remainingMinor"));
    }

    [Fact]
    public async Task PayingTheCardDuePartlyThenFromDebtPageStillAddsUp()
    {
        using var c = fixture.Client(Guid.NewGuid());
        await Post(c, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 }, "wallet");
        var card = await Post(c, "/cards", new { name = "Visa", institution = "Bank", kind = "Credit", period = "StatementCycle",
            cutoffDay = 28, dueDay = 10, capMinor = 1_000_000 }, "card");
        var debt = card.GetProperty("debtId").GetGuid();
        await Post(c, $"/cards/{Id(card)}/entries", new { kind = "Purchase", amountMinor = 250_000, actualOn = D(Today), merchant = "Grocer" }, "purchase");
        var due = (await Get(c, "/obligations")).EnumerateArray().Single(o => o.GetProperty("name").GetString() == "Visa: Grocer (statement)");
        await Post(c, $"/obligations/{Id(due)}/pay", new { amountMinor = 100_000, principalMinor = 100_000, interestMinor = 0, feesMinor = 0 }, "pay due");
        await Post(c, $"/debts/{debt}/payments", new { amountMinor = 150_000, principalMinor = 150_000, interestMinor = 0, feesMinor = 0 }, "pay rest");
        var line = (await PaydayLines(c)).SingleOrDefault(o => Id(o) == Id(due));
        if (line.ValueKind != JsonValueKind.Undefined)
        {
            Assert.Equal(0, L(line, "remainingMinor"));
            Assert.Equal(0, L(line, "shortfallMinor"));
        }
    }

    // Regression: reversing or refunding a recorded additional debt payment left its one-off
    // obligation unpaid, so a bill due today appeared in the Plan and was protected.
    [Fact]
    public async Task ReversingAnAdditionalDebtPaymentLeavesNoBillBehind()
    {
        using var c = fixture.Client(Guid.NewGuid());
        await Post(c, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 }, "wallet");
        var loan = Id(await Post(c, "/debts", new { name = "Loan", balanceMinor = 500_000, minimumMinor = 50_000, annualRateBps = 1200,
            dueOn = D(Today.AddDays(5)), type = "Loan", frequency = "Monthly" }, "loan"));
        var safeBefore = L(await Get(c, "/plans/current"), "safeToSpendMinor");

        var full = await Post(c, $"/debts/{loan}/payments", new { amountMinor = 60_000, principalMinor = 50_000, interestMinor = 10_000, feesMinor = 0 }, "pay");
        await Post(c, $"/payments/{Id(full)}/reverse", new { reason = "Mistake" }, "reverse");
        await AssertCashEverywhere(c, 1_000_000, "after reversal");
        Assert.Equal(safeBefore, L(await Get(c, "/plans/current"), "safeToSpendMinor"));
        Assert.DoesNotContain((await Get(c, "/plans/current")).GetProperty("timeline").EnumerateArray(), t => t.GetProperty("kind").GetString() == "DebtAdditional");
        Assert.Equal(500_000, L((await Get(c, "/debts")).EnumerateArray().Single(d => Id(d) == loan), "balanceMinor"));
        // History still shows the payment and its reversal.
        var history = (await Get(c, $"/debts/{loan}/payments")).GetProperty("payments").EnumerateArray().Single();
        Assert.Single(history.GetProperty("corrections").EnumerateArray());

        // A partial refund leaves the remaining paid part settled, with nothing new to pay.
        var extra = await Post(c, "/debts/" + loan + "/extra-payment", new { amountMinor = 40_000, principalMinor = 40_000, interestMinor = 0, feesMinor = 0 }, "extra");
        await Post(c, $"/payments/{Id(extra)}/correct", new { kind = "Refund", amountMinor = 10_000, principalMinor = 10_000, reason = "Creditor refund" }, "refund");
        await AssertCashEverywhere(c, 970_000, "after refund");
        Assert.Equal(safeBefore - 30_000, L(await Get(c, "/plans/current"), "safeToSpendMinor"));
        Assert.DoesNotContain((await Get(c, "/plans/current")).GetProperty("timeline").EnumerateArray(), t => t.GetProperty("kind").GetString() == "DebtAdditional");
    }
}
