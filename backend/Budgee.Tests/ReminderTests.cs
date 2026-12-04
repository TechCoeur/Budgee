using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Api.Jobs;
using Budgee.Domain.Reports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Budgee.Tests;

// BG-34 acceptance (in-app channel): generic content, suppression, retry without duplicates.
public sealed class ReminderTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    private ScheduledJobRunner Runner() => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:DeletionWorker"] = fixture.WorkerConnection(),
        ["ASPNETCORE_ENVIRONMENT"] = "Testing"
    }).Build(), fixture.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<ScheduledJobRunner>.Instance);

    [Fact]
    public async Task PaymentReminderIsGenericAndSuppressedOncePaid()
    {
        var runner = Runner();
        await Drain(runner);
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        var obligation = await Expense(client, "Landlord Reyes", 123_456, Today.AddDays(1));

        await RunDaily(runner, owner);
        var notice = Assert.Single(await Notices(client));
        Assert.Equal("PaymentDue", notice.GetProperty("kind").GetString());
        Assert.Equal("Payment due tomorrow", notice.GetProperty("title").GetString());
        var text = notice.GetRawText();
        Assert.DoesNotContain("Landlord", text);
        Assert.DoesNotContain("1234", text);
        Assert.DoesNotContain("1,234", text);
        // The stored notice has ids and dates only.
        Assert.Equal(["Id", "Kind", "DedupKey", "SubjectId", "On", "CreatedAt", "ReadAt", "DismissedAt", "UserId"],
            await Columns("in_app_notices"));

        await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 123_456 });
        Assert.Empty(await Notices(client));
    }

    [Fact]
    public async Task DisabledPreferencesSuppressQueuedAndFutureReminders()
    {
        var runner = Runner();
        await Drain(runner);
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        await Expense(client, "Water", 5_000, Today.AddDays(2));
        await RunDaily(runner, owner);
        Assert.Single(await Notices(client));

        // Disabled after the reminder was queued: it is no longer shown.
        await Write(client, "/reminder-settings", new { paymentDueEnabled = false, shortageEnabled = true, weeklyReportEnabled = true, leadDays = 2 }, HttpMethod.Put);
        Assert.Empty(await Notices(client));
        await Expense(client, "Power", 5_000, Today.AddDays(1));
        var job = await InsertDailyJob(owner);
        var claimed = await ClaimFor(runner, owner);
        Assert.Equal(job, claimed.Id);
        Assert.Equal(JobOutcome.Succeeded, await runner.Process(claimed, CancellationToken.None));
        Assert.Equal(1L, await Count(owner));

        // Lead time 0 means only same-day items.
        await Write(client, "/reminder-settings", new { paymentDueEnabled = true, shortageEnabled = true, weeklyReportEnabled = true, leadDays = 0 }, HttpMethod.Put);
        var settings = await client.GetFromJsonAsync<JsonElement>("/api/v1/reminder-settings");
        Assert.Equal(0, settings.GetProperty("leadDays").GetInt32());
        using var invalid = await Send(client, "/reminder-settings", new { paymentDueEnabled = true, shortageEnabled = true, weeklyReportEnabled = true, leadDays = 30 }, HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task RetriedReminderJobsRecordOneNoticeAndShortagesAreFlagged()
    {
        var runner = Runner();
        await Drain(runner);
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 0, bufferMinor = 0, plannedSavingsMinor = 0 });
        await Expense(client, "Tuition", 50_000, Today.AddDays(1));

        var job = await ClaimFor(runner, owner, "daily_reminders", enqueue: true);
        await runner.Run(job, CancellationToken.None);
        await Task.WhenAll(runner.Run(job, CancellationToken.None), runner.Run(job, CancellationToken.None));
        Assert.Equal(JobOutcome.Succeeded, await runner.Process(job, CancellationToken.None));
        // A separate job for the same day adds nothing either.
        await InsertDailyJob(owner);
        await ClaimAndProcess(runner, owner);
        Assert.Equal(2L, await Count(owner));
        var kinds = (await Notices(client)).Where(n => n.GetProperty("kind").GetString() != "WeeklyReportReady").Select(n => n.GetProperty("kind").GetString()!).Order().ToArray();
        Assert.Equal(["PaymentDue", "Shortage"], kinds);

        // Dismissed notices stay dismissed.
        var before = (await Notices(client)).Length;
        var id = (await Notices(client))[0].GetProperty("id").GetGuid();
        await Write(client, $"/notices/{id}/dismiss", new { });
        Assert.Equal(before - 1, (await Notices(client)).Length);
        Assert.Empty(await fixture.Client(Guid.NewGuid()).GetFromJsonAsync<JsonElement[]>("/api/v1/notices") ?? []);
    }

    [Fact]
    public async Task WeeklyReportJobAnnouncesTheReportOnce()
    {
        var runner = Runner();
        await Drain(runner);
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 1_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        var job = await ClaimFor(runner, owner, "weekly_report", enqueue: true);
        await runner.Run(job, CancellationToken.None);
        Assert.Equal(JobOutcome.Succeeded, await runner.Process(job, CancellationToken.None));
        var notice = Assert.Single(await Notices(client, reports: true));
        Assert.Equal("WeeklyReportReady", notice.GetProperty("kind").GetString());
        Assert.Equal(Today.ToString("yyyy-MM-dd"), notice.GetProperty("on").GetString());
        // Retrying the same job does not announce the report twice.
        await runner.Run(job, CancellationToken.None);
        Assert.Single(await Notices(client, reports: true));
    }

    private async Task RunDaily(ScheduledJobRunner runner, Guid owner)
    {
        var job = await ClaimFor(runner, owner, "daily_reminders", enqueue: true);
        Assert.Equal(JobOutcome.Succeeded, await runner.Process(job, CancellationToken.None));
    }

    private static async Task ClaimAndProcess(ScheduledJobRunner runner, Guid owner) =>
        Assert.Equal(JobOutcome.Succeeded, await runner.Process(await ClaimFor(runner, owner), CancellationToken.None));

    private static async Task<ClaimedJob> ClaimFor(ScheduledJobRunner runner, Guid owner, string kind = "daily_reminders", bool enqueue = false)
    {
        if (enqueue) await runner.EnqueueDue(CancellationToken.None);
        while (await runner.Claim(CancellationToken.None) is { } job)
        {
            if (job.UserId == owner && job.Kind == kind) return job;
            await runner.Process(job, CancellationToken.None);
        }
        throw new Xunit.Sdk.XunitException("No ready job for this tenant.");
    }

    private static async Task Drain(ScheduledJobRunner runner)
    {
        await runner.EnqueueDue(CancellationToken.None);
        while (await runner.ProcessNext(CancellationToken.None) is not null) { }
    }

    private async Task<Guid> InsertDailyJob(Guid owner)
    {
        var id = Guid.NewGuid();
        await fixture.OwnerSql($"INSERT INTO budgee.scheduled_jobs (\"Id\", \"Kind\", \"DedupKey\", \"UserId\", \"RunOn\") VALUES ('{id}', 'daily_reminders', 'test:{id}', '{owner}', CURRENT_DATE)");
        return id;
    }

    private async Task<long> Count(Guid owner)
    {
        await using var connection = new NpgsqlConnection(fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM budgee.in_app_notices WHERE \"UserId\" = '{owner}' AND \"Kind\" <> 2", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string[]> Columns(string table)
    {
        await using var connection = new NpgsqlConnection(fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT column_name FROM information_schema.columns WHERE table_schema = 'budgee' AND table_name = '{table}' ORDER BY ordinal_position", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return [.. names];
    }

    // Payment and shortage notices; report notices only when asked for.
    private static async Task<JsonElement[]> Notices(HttpClient client, bool reports = false) =>
        (await client.GetFromJsonAsync<JsonElement[]>("/api/v1/notices") ?? [])
            .Where(n => reports == (n.GetProperty("kind").GetString() == "WeeklyReportReady")).ToArray();

    private static async Task<Guid> Expense(HttpClient client, string name, long amount, DateOnly due)
    {
        var series = (await (await Write(client, "/expenses", new { name, amountMinor = amount, firstOn = due, frequency = "Once", essential = true }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        return (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .Single(o => o.GetProperty("seriesId").GetGuid() == series).GetProperty("id").GetGuid();
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, string path, object body, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body, HttpMethod? method = null)
    {
        var response = await Send(client, path, body, method);
        Assert.True(response.IsSuccessStatusCode, path + " " + await response.Content.ReadAsStringAsync());
        return response;
    }
}
