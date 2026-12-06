using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
namespace Budgee.Tests;

// BG-55 payday interval grouping: Gherkin scenarios and edge cases.
public sealed class PaydayPlanTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);
    private static IncomeEvent Pay(DateOnly on, long amount = 2_000_000, bool payday = true, bool confirmed = false) => new()
    {
        Id = Guid.NewGuid(), SourceId = Guid.NewGuid(), Name = payday ? "Salary" : "Side gig", AmountMinor = amount, ExpectedOn = on, IsPayday = payday,
        ConfirmedAt = confirmed ? new DateTimeOffset(on.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null,
        ActualAmountMinor = confirmed ? amount : null, ReceivedOn = confirmed ? on : null
    };
    private static Obligation Bill(DateOnly due, long amount, ObligationKind kind = ObligationKind.EssentialExpense, string name = "Bill", long paid = 0) =>
        new() { Id = Guid.NewGuid(), Name = name, AmountMinor = amount, Kind = kind, DueOn = due, PaidMinor = paid };
    private static PaydayPlanResult Plan(long cash, DateOnly end, IReadOnlyList<IncomeEvent> income, params Obligation[] items)
    {
        var forecast = Forecast.Calculate(new(cash, 0, 0, Today, end, income, items.Where(o => o.RemainingMinor > 0).ToList()));
        return PaydayPlan.Build(Today, end, cash, income, items, forecast.Funding!);
    }
    private static PaydayInterval Starting(PaydayPlanResult plan, DateOnly? start) => Assert.Single(plan.Intervals, i => i.StartsOn == start);

    [Fact]
    public void RespectsBothBoundariesAcrossMonths()
    {
        var paydays = new[] { new DateOnly(2026, 11, 25), new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 10) };
        Assert.Equal(new DateOnly(2026, 11, 25), PaydayPlan.IntervalStart(new(2026, 12, 9), paydays));
        Assert.Equal(new DateOnly(2026, 12, 10), PaydayPlan.IntervalStart(new(2026, 12, 10), paydays));
        Assert.Equal(new DateOnly(2026, 12, 10), PaydayPlan.IntervalStart(new(2026, 12, 24), paydays));
        Assert.Equal(new DateOnly(2026, 12, 25), PaydayPlan.IntervalStart(new(2026, 12, 25), paydays));
        Assert.Equal(new DateOnly(2026, 12, 25), PaydayPlan.IntervalStart(new(2027, 1, 9), paydays));

        var income = new[] { Pay(paydays[0], confirmed: true), Pay(paydays[1]), Pay(paydays[2]), Pay(paydays[3]) };
        var dec9 = Bill(new(2026, 12, 9), 1000); var dec10 = Bill(new(2026, 12, 10), 1000); var dec24 = Bill(new(2026, 12, 24), 1000);
        var dec25 = Bill(new(2026, 12, 25), 1000); var jan9 = Bill(new(2027, 1, 9), 1000);
        var plan = Plan(100_000, new(2027, 1, 9), income, dec9, dec10, dec24, dec25, jan9);

        Assert.Equal([dec9.Id], Starting(plan, paydays[0]).Obligations.Select(o => o.Id));
        Assert.Equal(new DateOnly(2026, 12, 9), Starting(plan, paydays[0]).EndsOn);
        Assert.True(Starting(plan, paydays[0]).IsCurrent);
        Assert.Equal([dec10.Id, dec24.Id], Starting(plan, paydays[1]).Obligations.Select(o => o.Id));
        Assert.Equal(new DateOnly(2026, 12, 24), Starting(plan, paydays[1]).EndsOn);
        Assert.Equal([dec25.Id, jan9.Id], Starting(plan, paydays[2]).Obligations.Select(o => o.Id));
        Assert.Equal(new DateOnly(2027, 1, 9), Starting(plan, paydays[2]).EndsOn);
        Assert.DoesNotContain(plan.Intervals, i => i.StartsOn == paydays[3]);
    }

    [Fact]
    public void ExplainsThePaydayPlanWithoutTreatingExpectedIncomeAsCash()
    {
        var dec10 = new DateOnly(2026, 12, 10);
        var plan = Plan(0, new(2027, 1, 31), [Pay(dec10, 2_000_000), Pay(new(2026, 12, 25), 2_000_000)],
            Bill(new(2026, 12, 15), 700_000, name: "Groceries"), Bill(new(2026, 12, 24), 500_000, ObligationKind.DebtMinimum, "Loan"));
        var interval = Starting(plan, dec10);
        Assert.Equal(1_200_000, interval.TotalDueMinor);
        Assert.Equal(800_000, interval.ProjectedRemainderMinor);
        Assert.Equal(2_000_000, interval.ExpectedIncomeMinor);
        Assert.Equal(0, interval.ConfirmedIncomeMinor);
        Assert.Equal("expected", Assert.Single(interval.Income).Status);
        Assert.Null(interval.Income[0].ConfirmedMinor);
        Assert.Equal(0, plan.ConfirmedAvailableMinor);
        Assert.Equal(0, interval.ShortfallMinor);
        Assert.All(interval.Obligations, o => Assert.Equal(o.AmountMinor, o.ExpectedFundedMinor));
    }

    [Fact]
    public void IncomeAfterTheDueDateExposesADatedShortageAndPaysNothing()
    {
        var rent = Bill(new(2026, 12, 8), 500_000, name: "Rent");
        var plan = Plan(100_000, new(2026, 12, 31), [Pay(new(2026, 12, 2), confirmed: true), Pay(new(2026, 12, 10), 2_000_000)], rent);
        var current = Assert.Single(plan.Intervals, i => i.IsCurrent);
        var shortage = Assert.Single(current.Shortages);
        Assert.Equal((rent.Id, new DateOnly(2026, 12, 8), 400_000L), (shortage.ObligationId, shortage.DueOn, shortage.ShortfallMinor));
        Assert.Equal(0, rent.PaidMinor);
        Assert.Equal(0, Assert.Single(current.Obligations).PaidMinor);
    }

    [Fact]
    public void InsufficientIncomeProducesAShortfallInItsInterval()
    {
        var plan = Plan(0, new(2026, 12, 31), [Pay(new(2026, 12, 10), 500_000), Pay(new(2026, 12, 25), 500_000)],
            Bill(new(2026, 12, 20), 800_000));
        var interval = Starting(plan, new DateOnly(2026, 12, 10));
        Assert.Equal(-300_000, interval.ProjectedRemainderMinor);
        Assert.Equal(300_000, interval.ShortfallMinor);
    }

    [Fact]
    public void NonPaydayIncomeCountsButDoesNotSplitIntervals()
    {
        var dec10 = new DateOnly(2026, 12, 10);
        var plan = Plan(0, new(2026, 12, 31), [Pay(dec10, 1_000_000), Pay(new(2026, 12, 15), 200_000, payday: false), Pay(new(2026, 12, 25))],
            Bill(new(2026, 12, 20), 100_000));
        Assert.Equal([new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 25)], plan.Paydays);
        var interval = Starting(plan, dec10);
        Assert.Equal(new DateOnly(2026, 12, 24), interval.EndsOn);
        Assert.Equal(1_200_000, interval.ExpectedIncomeMinor);
        Assert.Equal(2, interval.Income.Count);
    }

    [Fact]
    public void LateIncomeIsListedButNeverCounted()
    {
        var plan = Plan(0, new(2026, 12, 31), [Pay(new(2026, 12, 1), 1_000_000), Pay(new(2026, 12, 10))], Bill(new(2026, 12, 5), 100_000));
        var current = Assert.Single(plan.Intervals, i => i.IsCurrent);
        Assert.Equal(new DateOnly(2026, 12, 1), current.StartsOn);
        Assert.Equal("late", Assert.Single(current.Income).Status);
        Assert.Equal(0, current.ExpectedIncomeMinor);
        Assert.Equal(-100_000, current.ProjectedRemainderMinor);
        Assert.Equal(100_000, current.ShortfallMinor);
    }

    [Fact]
    public void OverdueUnpaidObligationsBelongToTheCurrentInterval()
    {
        var overdue = Bill(new(2026, 11, 20), 50_000);
        var paidEarlier = Bill(new(2026, 11, 20), 50_000, paid: 50_000);
        var plan = Plan(100_000, new(2026, 12, 31), [Pay(new(2026, 12, 2), confirmed: true), Pay(new(2026, 12, 10))], overdue, paidEarlier);
        var current = Assert.Single(plan.Intervals, i => i.IsCurrent);
        var line = Assert.Single(current.Obligations);
        Assert.Equal(overdue.Id, line.Id);
        Assert.True(line.Overdue);
        Assert.Equal(2_000_000, current.ConfirmedIncomeMinor);
        Assert.DoesNotContain(plan.Intervals.SelectMany(i => i.Obligations), o => o.Id == paidEarlier.Id);
    }

    [Fact]
    public void PaidPortionsStayInTheirIntervalTotals()
    {
        var partly = Bill(new(2026, 12, 3), 300_000, paid: 100_000);
        var plan = Plan(500_000, new(2026, 12, 31), [Pay(new(2026, 12, 2), 1_000_000, confirmed: true), Pay(new(2026, 12, 10))], partly);
        var current = Assert.Single(plan.Intervals, i => i.IsCurrent);
        Assert.Equal((300_000L, 100_000L, 200_000L, 700_000L), (current.TotalDueMinor, current.PaidMinor, current.RemainingDueMinor, current.ProjectedRemainderMinor));
    }

    [Fact]
    public void MonthEndPaydaysHandleFebruary()
    {
        var feb28 = new DateOnly(2027, 2, 28);
        var paydays = Recurrence.Expand(new(2027, 1, 31), Frequency.Monthly, new(2027, 3, 31));
        Assert.Equal([new DateOnly(2027, 1, 31), feb28, new DateOnly(2027, 3, 31)], paydays);
        Assert.Equal(new DateOnly(2027, 1, 31), PaydayPlan.IntervalStart(new(2027, 2, 27), paydays));
        Assert.Equal(feb28, PaydayPlan.IntervalStart(new(2027, 3, 1), paydays));
        Assert.Equal(feb28, PaydayPlan.IntervalStart(new(2027, 3, 30), paydays));
    }

    [Fact]
    public void WithoutPaydaysEverythingIsOneInterval()
    {
        var plan = Plan(100_000, new(2026, 12, 31), [Pay(new(2026, 12, 10), payday: false)], Bill(new(2026, 12, 20), 1000));
        var only = Assert.Single(plan.Intervals);
        Assert.Null(only.StartsOn);
        Assert.Single(only.Obligations);
    }

    [Fact]
    public void SameDayObligationsKeepPriorityOrder()
    {
        var dec10 = new DateOnly(2026, 12, 10);
        var optional = Bill(dec10, 1000, ObligationKind.OtherExpense, "Optional");
        var essential = Bill(dec10, 1000, ObligationKind.EssentialExpense, "Essential");
        var plan = Plan(0, new(2026, 12, 31), [Pay(dec10)], optional, essential);
        Assert.Equal(["Essential", "Optional"], Starting(plan, dec10).Obligations.Select(o => o.Name));
    }

    private static Obligation WithBill(Obligation o) { o.IsBill = true; return o; }

    // BG-64: totals to set aside per payday, by type, excluding paid amounts.
    [Fact]
    public void TotalPayablesPerPaydayByTypeExcludePaidAmounts()
    {
        var dec10 = new DateOnly(2026, 12, 10);
        var loanId = Guid.NewGuid(); var cardId = Guid.NewGuid(); var otherDebtId = Guid.NewGuid();
        var types = new Dictionary<Guid, string> { [loanId] = "Loan", [cardId] = "CreditCard", [otherDebtId] = "Other" };
        Obligation Debt(Guid debtId, long amount, string name, string category = "Other") =>
            new() { Id = Guid.NewGuid(), Name = name, AmountMinor = amount, Kind = ObligationKind.DebtMinimum, DueOn = new(2026, 12, 15), DebtId = debtId, Category = category };
        var items = new[]
        {
            WithBill(Bill(new(2026, 12, 12), 300_000, name: "Electricity")),
            Bill(new(2026, 12, 13), 100_000, ObligationKind.OtherExpense, "Dining"),
            Bill(new(2026, 12, 14), 200_000, name: "Water", paid: 200_000),
            Debt(loanId, 500_000, "Car loan"), Debt(cardId, 250_000, "Visa", "Credit card"), Debt(otherDebtId, 50_000, "Friend"),
        };
        var income = new[] { Pay(dec10, 3_000_000) };
        var forecast = Forecast.Calculate(new(0, 0, 0, Today, new(2026, 12, 31), income, items.Where(o => o.RemainingMinor > 0).ToList()));
        var plan = PaydayPlan.Build(Today, new(2026, 12, 31), 0, income, items, forecast.Funding!, types);
        var interval = Starting(plan, dec10);
        Assert.Equal(1_200_000, interval.ToSetAsideMinor);
        Assert.Equal(interval.RemainingDueMinor, interval.ToSetAsideMinor);
        Assert.Equal(interval.Obligations.Sum(o => o.RemainingMinor), interval.ToSetAsideMinor);
        Assert.Equal(
            [("bills", 300_000L, 1), ("cards", 250_000L, 1), ("debts", 50_000L, 1), ("loans", 500_000L, 1), ("other", 100_000L, 1)],
            interval.Payables!.Select(p => (p.Type, p.RemainingMinor, p.Count)));
        Assert.Equal(interval.ToSetAsideMinor, interval.Payables!.Sum(p => p.RemainingMinor));
        Assert.Equal(3_000_000 - 1_400_000, interval.ProjectedRemainderMinor);
    }

    [Fact]
    public void UnpaidItemsFromAnEarlierPaydayAreLabelledCarriedOver()
    {
        var nov25 = new DateOnly(2026, 11, 25); var dec2 = new DateOnly(2026, 12, 2);
        var late = Bill(new(2026, 11, 28), 400_000, name: "Internet");
        var current = Bill(new(2026, 12, 5), 100_000, name: "Phone");
        var plan = Plan(1_000_000, new(2026, 12, 31), [Pay(nov25, confirmed: true), Pay(dec2, confirmed: true), Pay(new(2026, 12, 10))], late, current);
        var now = Assert.Single(plan.Intervals, i => i.IsCurrent);
        Assert.Equal(dec2, now.StartsOn);
        var line = Assert.Single(now.Obligations, o => o.Id == late.Id);
        Assert.True(line.CarriedOver);
        Assert.True(line.Overdue);
        Assert.False(Assert.Single(now.Obligations, o => o.Id == current.Id).CarriedOver);
        Assert.Equal(400_000, now.CarriedOverMinor);
        Assert.Equal(500_000, now.ToSetAsideMinor);
    }
}

public sealed class PaydayPlanApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static string Day(int days) => Today.AddDays(days).ToString("yyyy-MM-dd");
    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }
    private static async Task<Guid> Id(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }
    private static JsonElement Interval(JsonElement plan, string start) =>
        plan.GetProperty("intervals").EnumerateArray().Single(i => i.GetProperty("startsOn").GetString() == start);

    [Fact]
    public async Task FutureEditsRegroupWithoutTouchingConfirmedHistory()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        (await Write(client, "/me", new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        var first = await Id(await Write(client, "/income-sources", new { name = "Salary A", amountMinor = 2_000_000, firstOn = Day(2), frequency = "Monthly" }));
        await Id(await Write(client, "/income-sources", new { name = "Salary B", amountMinor = 1_500_000, firstOn = Day(17), frequency = "Monthly" }));
        await Id(await Write(client, "/income-sources", new { name = "Side gig", amountMinor = 300_000, firstOn = Day(9), frequency = "Once", isPayday = false }));
        (await Write(client, "/expenses", new { name = "Rent", amountMinor = 700_000, firstOn = Day(5), frequency = "Once", essential = true })).EnsureSuccessStatusCode();

        var plan = await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/paydays?horizonEnd={Day(30)}");
        var a = Interval(plan, Day(2));
        Assert.Equal(Day(16), a.GetProperty("endsOn").GetString());
        Assert.Equal(2_300_000, a.GetProperty("expectedIncomeMinor").GetInt64());
        Assert.Equal(700_000, a.GetProperty("totalDueMinor").GetInt64());
        Assert.Equal(1_600_000, a.GetProperty("projectedRemainderMinor").GetInt64());

        // Confirm the first payday, then change the source's future amount and stop treating it as a payday.
        var events = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var firstEvent = events.EnumerateArray().Where(e => e.GetProperty("sourceId").GetGuid() == first).OrderBy(e => e.GetProperty("expectedOn").GetString()).First();
        (await Write(client, $"/income-events/{firstEvent.GetProperty("id").GetGuid()}/receive", new { actualAmountMinor = 1_900_000, receivedOn = Day(0) })).EnsureSuccessStatusCode();
        (await Write(client, $"/income-sources/{first}", new { name = "Salary A", amountMinor = 2_500_000, active = true }, HttpMethod.Put)).EnsureSuccessStatusCode();

        plan = await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/paydays?horizonEnd={Day(40)}");
        a = Interval(plan, Day(2));
        Assert.Equal(1_900_000, a.GetProperty("confirmedIncomeMinor").GetInt64());
        Assert.Equal(300_000, a.GetProperty("expectedIncomeMinor").GetInt64());
        var nextMonth = Today.AddDays(2).AddMonths(1).ToString("yyyy-MM-dd");
        Assert.Equal(2_500_000, Interval(plan, nextMonth).GetProperty("expectedIncomeMinor").GetInt64());
        var stored = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events")).EnumerateArray()
            .Single(e => e.GetProperty("id").GetGuid() == firstEvent.GetProperty("id").GetGuid());
        Assert.Equal(2_000_000, stored.GetProperty("amountMinor").GetInt64());
        Assert.Equal(1_900_000, stored.GetProperty("actualAmountMinor").GetInt64());

        (await Write(client, $"/income-sources/{first}", new { name = "Salary A", amountMinor = 2_500_000, active = true, isPayday = false }, HttpMethod.Put)).EnsureSuccessStatusCode();
        plan = await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/paydays?horizonEnd={Day(40)}");
        Assert.DoesNotContain(plan.GetProperty("paydays").EnumerateArray(), d => d.GetString() == nextMonth);
        var sources = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-sources");
        Assert.False(sources.EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == first).GetProperty("isPayday").GetBoolean());

        // Grouping is read-only: no payment or cash change.
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).GetArrayLength());
    }

    [Fact]
    public async Task PayablesTotalDropsWhenAnItemIsPaidAndMatchesThePlan()
    {
        using var client = fixture.Client(Guid.NewGuid());
        (await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        await Id(await Write(client, "/income-sources", new { name = "Salary", amountMinor = 2_000_000, firstOn = Day(1), frequency = "Monthly" }));
        (await Write(client, "/bills", new { name = "Electricity", category = "Utilities", amountMinor = 300_000, firstOn = Day(3), frequency = "Once" })).EnsureSuccessStatusCode();
        var loan = await Id(await Write(client, "/debts", new { name = "Car loan", balanceMinor = 5_000_000, minimumMinor = 400_000, dueOn = Day(4), type = "Loan", frequency = "Once" }));
        var plan = await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/paydays?horizonEnd={Day(20)}");
        var interval = Interval(plan, Day(1));
        Assert.Equal(700_000, interval.GetProperty("toSetAsideMinor").GetInt64());
        var payables = interval.GetProperty("payables").EnumerateArray().ToDictionary(p => p.GetProperty("type").GetString()!, p => p.GetProperty("remainingMinor").GetInt64());
        Assert.Equal(new Dictionary<string, long> { ["bills"] = 300_000, ["loans"] = 400_000 }, payables);
        var forecast = await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/current?horizonEnd={Day(20)}");
        var breakdown = forecast.GetProperty("breakdown");
        Assert.Equal(breakdown.GetProperty("essentialsMinor").GetInt64() + breakdown.GetProperty("debtMinimumsMinor").GetInt64(),
            interval.GetProperty("toSetAsideMinor").GetInt64());

        var obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var due = obligations.EnumerateArray().Single(o => o.GetProperty("debtId").ValueKind == JsonValueKind.String && o.GetProperty("debtId").GetGuid() == loan);
        (await Write(client, $"/obligations/{due.GetProperty("id").GetGuid()}/pay", new { amountMinor = 400_000, allocationUnknown = true })).EnsureSuccessStatusCode();
        interval = Interval(await client.GetFromJsonAsync<JsonElement>($"/api/v1/plans/paydays?horizonEnd={Day(20)}"), Day(1));
        Assert.Equal(300_000, interval.GetProperty("toSetAsideMinor").GetInt64());
        Assert.Equal(400_000, interval.GetProperty("paidMinor").GetInt64());
        Assert.Equal("bills", Assert.Single(interval.GetProperty("payables").EnumerateArray()).GetProperty("type").GetString());
    }

    [Fact]
    public async Task PaydayPlanIsTenantScoped()
    {
        using var owner = fixture.Client(Guid.NewGuid());
        (await Write(owner, "/me", new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        await Id(await Write(owner, "/income-sources", new { name = "Salary", amountMinor = 2_000_000, firstOn = Day(3), frequency = "Monthly" }));
        using var other = fixture.Client(Guid.NewGuid());
        (await Write(other, "/me", new { availableMinor = 0, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        var plan = await other.GetFromJsonAsync<JsonElement>("/api/v1/plans/paydays");
        Assert.Equal(0, plan.GetProperty("paydays").GetArrayLength());
        Assert.Equal(0, plan.GetProperty("intervals")[0].GetProperty("income").GetArrayLength());
    }

    [Fact]
    public async Task HorizonBeyondNinetyDaysIsRejected()
    {
        using var client = fixture.Client(Guid.NewGuid());
        (await Write(client, "/me", new { availableMinor = 0, bufferMinor = 0, plannedSavingsMinor = 0 })).EnsureSuccessStatusCode();
        using var response = await client.GetAsync($"/api/v1/plans/paydays?horizonEnd={Day(91)}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
