using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Domain.Milestones;
using Npgsql;
namespace Budgee.Tests;

// BG-38 rules: behaviour counts only, anti-harm pause, supportive wording.
public sealed class MilestoneRuleTests
{
    [Fact]
    public void QualifiesByCountsNotAmounts()
    {
        var debt = Guid.NewGuid(); var goal = Guid.NewGuid();
        var keys = MilestoneRules.Qualifying(new(5, [debt], 1, [goal], false)).Select(k => k.DedupKey).ToList();
        Assert.Equal(["on_time_payments:1", "on_time_payments:5", $"debt_cleared:{debt}", "savings_contributions:1", $"savings_goal_reached:{goal}"], keys);
    }

    [Fact]
    public void ShortagePausesNewAwards() =>
        Assert.False(MilestoneRules.Awardable(new(3, [], 0, [], HasShortage: true)));

    [Fact]
    public void NextTargetsAndWording()
    {
        Assert.Equal(5, MilestoneRules.Next(MilestoneRules.OnTimeTargets, 1));
        Assert.Null(MilestoneRules.Next(MilestoneRules.OnTimeTargets, 50));
        Assert.Equal("First bill paid on time", MilestoneRules.Title("on_time_payments:1", null));
        Assert.Equal("10 bills paid on time", MilestoneRules.Title("on_time_payments:10", null));
        Assert.Equal("Car loan paid off", MilestoneRules.Title($"debt_cleared:{Guid.NewGuid()}", "Car loan"));
        foreach (var word in new[] { "fail", "lost", "broke", "behind", "streak", "rank" })
            Assert.DoesNotContain(word, string.Join(" ", MilestoneRules.Qualifying(new(50, [Guid.NewGuid()], 25, [Guid.NewGuid()], false))
                .Select(k => MilestoneRules.Title(k.DedupKey, "Name"))), StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class MilestoneTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    private static async Task<JsonElement> Write(HttpClient client, string path, object body, Guid? key = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }
    private static async Task<Guid> Expense(HttpClient client, string name, long amount, DateOnly on, bool essential = true)
    {
        await Write(client, "/expenses", new { name, amountMinor = amount, firstOn = on.ToString("yyyy-MM-dd"), frequency = "Once", essential });
        var obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        return obligations.EnumerateArray().Last(o => o.GetProperty("name").GetString() == name).GetProperty("id").GetGuid();
    }
    private static Task<JsonElement> Evaluate(HttpClient client, Guid? key = null) => Write(client, "/milestones/evaluate", new { }, key);
    private static async Task<JsonElement> Summary(HttpClient client) => await client.GetFromJsonAsync<JsonElement>("/api/v1/milestones");
    private async Task<long> Rows(Guid owner)
    {
        await using var connection = new NpgsqlConnection(fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM budgee.milestones WHERE \"UserId\" = '{owner}'", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task VerifiedOnTimePaymentIsAcknowledgedOnceAcrossRetries()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        var water = await Expense(client, "Water", 5_000, Today.AddDays(2));
        Assert.Equal(0, (await Evaluate(client)).GetProperty("awarded").GetInt32());
        await Write(client, $"/obligations/{water}/pay", new { amountMinor = 5_000 });

        var key = Guid.NewGuid();
        Assert.Equal(1, (await Evaluate(client, key)).GetProperty("awarded").GetInt32());
        Assert.Equal(1, (await Evaluate(client, key)).GetProperty("awarded").GetInt32()); // same-key retry replays the receipt
        Assert.Equal(0, (await Evaluate(client)).GetProperty("awarded").GetInt32());     // a fresh run adds nothing
        Assert.Equal(1, await Rows(owner));
        var summary = await Summary(client);
        var earned = Assert.Single(summary.GetProperty("earned").EnumerateArray());
        Assert.Equal("First bill paid on time", earned.GetProperty("title").GetString());
        Assert.Equal(1, summary.GetProperty("progress").GetProperty("onTimePayments").GetInt32());
        Assert.Equal(5, summary.GetProperty("progress").GetProperty("nextOnTimeTarget").GetInt32());
        Assert.DoesNotContain("5,000", summary.GetRawText());
        Assert.DoesNotContain("5000", summary.GetRawText());
    }

    [Fact]
    public async Task LatePaymentIsNotCountedAsOnTime()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        var bill = await Expense(client, "Phone", 5_000, Today);
        await fixture.OwnerSql($"UPDATE budgee.obligations SET \"DueOn\" = '{Today.AddDays(-3):yyyy-MM-dd}' WHERE \"Id\" = '{bill}'");
        await Write(client, $"/obligations/{bill}/pay", new { amountMinor = 5_000 });
        await Evaluate(client);
        Assert.Equal(0, (await Summary(client)).GetProperty("progress").GetProperty("onTimePayments").GetInt32());
        Assert.Equal(0, await Rows(owner));
    }

    [Fact]
    public async Task ShortagePausesRewardsAndKeepsRiskVisible()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        await Write(client, "/debts", new { name = "Loan", balanceMinor = 60_000, minimumMinor = 60_000, annualRateBps = 1200,
            dueOn = Today.AddDays(1).ToString("yyyy-MM-dd"), type = "Loan", frequency = "Once" });
        var minimum = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .Single(o => o.GetProperty("kind").GetString() == "DebtMinimum").GetProperty("id").GetGuid();
        // Paying the whole loan now leaves rent, due in 3 days, unfunded.
        await Write(client, $"/obligations/{minimum}/pay", new { amountMinor = 60_000, principalMinor = 60_000 });
        await Expense(client, "Rent", 80_000, Today.AddDays(3));

        var run = await Evaluate(client);
        Assert.True(run.GetProperty("paused").GetBoolean());
        Assert.Equal(0, run.GetProperty("awarded").GetInt32());
        var summary = await Summary(client);
        Assert.True(summary.GetProperty("paused").GetBoolean());
        Assert.Contains("not fully covered", summary.GetProperty("pausedReason").GetString());
        Assert.Empty(summary.GetProperty("earned").EnumerateArray());
        Assert.NotEmpty((await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current")).GetProperty("shortages").EnumerateArray());

        // Once the plan is covered again, the verified actions are acknowledged.
        await Write(client, "/me/adjustments", new { availableMinor = 200_000, reason = "Salary arrived early" });
        Assert.Equal(2, (await Evaluate(client)).GetProperty("awarded").GetInt32());
        var titles = (await Summary(client)).GetProperty("earned").EnumerateArray().Select(e => e.GetProperty("title").GetString()).ToList();
        Assert.Contains("Loan paid off", titles);
        Assert.Contains("First bill paid on time", titles);
    }

    [Fact]
    public async Task ReversalUpdatesProgressWithoutDuplicateOrPenalty()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        var bill = await Expense(client, "Internet", 5_000, Today.AddDays(2));
        var payment = (await Write(client, $"/obligations/{bill}/pay", new { amountMinor = 5_000 })).GetProperty("id").GetGuid();
        await Evaluate(client);
        await Write(client, $"/payments/{payment}/reverse", new { reason = "Bank reversed it" });

        var withdrawn = await Evaluate(client);
        Assert.Equal(1, withdrawn.GetProperty("withdrawn").GetInt32());
        var summary = await Summary(client);
        Assert.Empty(summary.GetProperty("earned").EnumerateArray());
        Assert.Equal(0, summary.GetProperty("progress").GetProperty("onTimePayments").GetInt32());

        await Write(client, $"/obligations/{bill}/pay", new { amountMinor = 5_000 });
        var restored = await Evaluate(client);
        Assert.Equal(1, restored.GetProperty("restored").GetInt32());
        Assert.Equal(0, restored.GetProperty("awarded").GetInt32());
        Assert.Equal(1, await Rows(owner));
        Assert.Single((await Summary(client)).GetProperty("earned").EnumerateArray());
    }

    [Fact]
    public async Task OptOutStopsAwardsAndHidesAcknowledgements()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        Assert.True((await client.GetFromJsonAsync<JsonElement>("/api/v1/milestone-settings")).GetProperty("enabled").GetBoolean());
        await Write(client, "/milestone-settings", new { enabled = false }, method: HttpMethod.Put);
        var bill = await Expense(client, "Water", 5_000, Today.AddDays(2));
        await Write(client, $"/obligations/{bill}/pay", new { amountMinor = 5_000 });
        Assert.Equal(0, (await Evaluate(client)).GetProperty("awarded").GetInt32());
        var summary = await Summary(client);
        Assert.False(summary.GetProperty("enabled").GetBoolean());
        Assert.Empty(summary.GetProperty("earned").EnumerateArray());
        Assert.Equal(0, await Rows(owner));
    }

    [Fact]
    public async Task OtherTenantsCannotSeeMilestones()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        var bill = await Expense(client, "Water", 5_000, Today.AddDays(2));
        await Write(client, $"/obligations/{bill}/pay", new { amountMinor = 5_000 });
        await Evaluate(client);
        using var other = fixture.Client(Guid.NewGuid());
        await Write(other, "/me", new { availableMinor = 1_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        Assert.Empty((await Summary(other)).GetProperty("earned").EnumerateArray());
        await using var db = fixture.RuntimeContext(Guid.NewGuid());
        Assert.Equal(0, db.Set<Milestone>().Count());
    }
}
