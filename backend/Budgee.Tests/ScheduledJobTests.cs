using System.Net;
using System.Net.Http.Json;
using Budgee.Api.Jobs;
using Budgee.Domain.Audit;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Budgee.Tests;

// BG-33 acceptance: idempotent scheduled processing, dead letters and deleted accounts.
public sealed class ScheduledJobTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    private ScheduledJobRunner Runner()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DeletionWorker"] = fixture.WorkerConnection(),
            ["ASPNETCORE_ENVIRONMENT"] = "Testing"
        }).Build();
        return new ScheduledJobRunner(config, fixture.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<ScheduledJobRunner>.Instance);
    }

    [Fact]
    public async Task RecurrenceExtensionCreatesDatedEventsOnceAcrossRetriesLeaseExpiryAndConcurrency()
    {
        var runner = Runner();
        await Drain(runner);
        var owner = Guid.NewGuid();
        await CreateWallet(owner, 50_000);
        var (income, expense, stopped, debtId) = await SeedAgedSchedules(owner);

        // Scheduling twice on the same local day creates one job.
        await runner.EnqueueDue(CancellationToken.None);
        await runner.EnqueueDue(CancellationToken.None);
        Assert.Equal(1, await Scalar<long>($"SELECT count(*) FROM budgee.scheduled_jobs WHERE \"UserId\" = '{owner}' AND \"Kind\" = 'recurrence_extension'"));

        // Crash after the tenant commit but before finishing the job.
        var first = await ClaimFor(runner, owner);
        await runner.Run(first, CancellationToken.None);
        var afterFirst = await Snapshot(owner);
        await fixture.OwnerSql($"UPDATE budgee.scheduled_jobs SET \"LeaseUntil\" = now() - interval '1 second' WHERE \"Id\" = '{first.Id}'");

        // A second worker reclaims the expired lease; two runs race on it as well.
        var second = await ClaimFor(runner, owner);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(2, second.Attempts);
        await Task.WhenAll(runner.Run(second, CancellationToken.None), runner.Run(second, CancellationToken.None));
        Assert.Equal(JobOutcome.Succeeded, await runner.Process(second, CancellationToken.None));
        // The stale worker's lease can no longer finish or fail the job.
        Assert.Equal(JobOutcome.LeaseLost, await runner.Process(first, CancellationToken.None));
        Assert.Equal("succeeded", await Scalar<string>($"SELECT \"Status\" FROM budgee.scheduled_jobs WHERE \"Id\" = '{first.Id}'"));

        var final = await Snapshot(owner);
        Assert.Equal(afterFirst, final);
        await using var db = fixture.RuntimeContext(owner);
        var horizon = Today.AddDays(366);
        var incomeDates = await db.Set<IncomeEvent>().Where(i => i.SourceId == income).Select(i => i.ExpectedOn).ToListAsync();
        Assert.Equal(incomeDates.Count, incomeDates.Distinct().Count());
        Assert.Equal(Recurrence.Expand(Today.AddDays(-28), Frequency.Weekly, horizon), incomeDates.Order().ToList());
        var expenseDates = await db.Set<Obligation>().Where(o => o.SeriesId == expense).Select(o => o.DueOn).ToListAsync();
        Assert.Equal(Recurrence.Expand(Today.AddMonths(-2), Frequency.Monthly, horizon), expenseDates.Order().ToList());
        Assert.All(await db.Set<Obligation>().Where(o => o.SeriesId == expense && o.DueOn > Today.AddDays(200)).ToListAsync(),
            o => Assert.Equal(4_000, o.AmountMinor));
        // A cancelled series stays stopped.
        Assert.Equal(3, await db.Set<Obligation>().CountAsync(o => o.SeriesId == stopped));
        var minimums = await db.Set<Obligation>().Where(o => o.DebtId == debtId).Select(o => o.DueOn).ToListAsync();
        Assert.Equal(Recurrence.Expand(Today.AddDays(-14), Frequency.Biweekly, horizon), minimums.Order().ToList());

        // Scheduled processing never infers receipts, payments or cash movement.
        Assert.Equal(0, await db.Set<IncomeEvent>().CountAsync(i => i.ConfirmedAt != null));
        Assert.Equal(0, await db.Set<Payment>().CountAsync());
        Assert.Equal(50_000, (await db.Set<Wallet>().SingleAsync()).AvailableMinor);
        Assert.Equal(3, await db.Set<AuditEvent>().CountAsync(a => a.Action == "RecurrenceHorizonExtended"));

        // The next day's run is a no-op once the horizon is full.
        var replay = await InsertJob(owner, "recurrence_extension");
        var again = await ClaimFor(runner, owner);
        Assert.Equal(replay, again.Id);
        Assert.Equal(JobOutcome.Succeeded, await runner.Process(again, CancellationToken.None));
        Assert.Equal(final, await Snapshot(owner));
    }

    [Fact]
    public async Task ExhaustedRetriesBecomePrivacySafeOperatorVisibleDeadLetters()
    {
        var runner = Runner();
        await Drain(runner);
        var owner = Guid.NewGuid();
        await CreateWallet(owner, 1_000);
        var id = await InsertJob(owner, "unsupported_kind", maxAttempts: 2);

        Assert.Equal(JobOutcome.Retrying, await runner.Process(await ClaimFor(runner, owner, "unsupported_kind"), CancellationToken.None));
        // Backoff: not claimable until the retry time.
        Assert.Null(await runner.Claim(CancellationToken.None));
        var retryAt = await Scalar<DateTime>($"SELECT \"NextAttemptAt\" FROM budgee.scheduled_jobs WHERE \"Id\" = '{id}'");
        Assert.True(retryAt > DateTime.UtcNow.AddSeconds(20));
        await fixture.OwnerSql($"UPDATE budgee.scheduled_jobs SET \"NextAttemptAt\" = now() WHERE \"Id\" = '{id}'");
        Assert.Equal(JobOutcome.DeadLettered, await runner.Process(await ClaimFor(runner, owner, "unsupported_kind"), CancellationToken.None));
        Assert.Null(await runner.Claim(CancellationToken.None));

        await using var worker = new NpgsqlConnection(fixture.WorkerConnection());
        await worker.OpenAsync();
        await using var failures = new NpgsqlCommand("SELECT * FROM budgee.scheduled_job_failures()", worker);
        await using var reader = await failures.ExecuteReaderAsync();
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        Assert.Equal(["Id", "Kind", "RunOn", "Attempts", "LastErrorCode", "FinishedAt"], columns);
        var found = false;
        while (await reader.ReadAsync())
            if (reader.GetGuid(0) == id) { found = true; Assert.Equal(2, reader.GetInt32(3)); Assert.Equal("UNKNOWN_JOB_KIND", reader.GetString(4)); }
        Assert.True(found);
    }

    [Fact]
    public async Task JobsForDeletedAccountsAreDiscardedWithoutRestoringData()
    {
        var runner = Runner();
        await Drain(runner);
        var queued = Guid.NewGuid();
        var running = Guid.NewGuid();
        await CreateWallet(queued, 1_000);
        await CreateWallet(running, 1_000);
        await SeedAgedSchedules(queued);
        await SeedAgedSchedules(running);
        var queuedJob = await InsertJob(queued, "recurrence_extension");
        var runningJob = await InsertJob(running, "recurrence_extension");
        var before = await Snapshot(running);

        // Deletion completed before the job started: it is never handed to a worker.
        await fixture.OwnerSql($"INSERT INTO budgee.account_deletion_jobs (\"UserId\", \"Phase\") VALUES ('{queued}', 'completed')");
        var claimed = await ClaimFor(runner, running);
        Assert.Equal(runningJob, claimed.Id);
        Assert.Equal("discarded", await Scalar<string>($"SELECT \"Status\" FROM budgee.scheduled_jobs WHERE \"Id\" = '{queuedJob}'"));

        // Deletion requested after the claim: the tenant write is refused and discarded.
        await fixture.OwnerSql($"INSERT INTO budgee.account_deletion_jobs (\"UserId\") VALUES ('{running}')");
        Assert.Equal(JobOutcome.Discarded, await runner.Process(claimed, CancellationToken.None));
        Assert.Equal(before, await Snapshot(running));

        // Deleted tenants are no longer scheduled.
        await runner.EnqueueDue(CancellationToken.None);
        Assert.Equal(0, await Scalar<long>($"SELECT count(*) FROM budgee.job_schedules WHERE \"UserId\" IN ('{queued}', '{running}')"));
    }

    [Fact]
    public async Task RuntimeRoleCannotReadOrDriveTheQueue()
    {
        await using var runtime = new NpgsqlConnection(fixture.RuntimeConnectionString);
        await runtime.OpenAsync();
        foreach (var sql in new[] { "SELECT count(*) FROM budgee.scheduled_jobs", "SELECT count(*) FROM budgee.job_schedules",
                     "SELECT * FROM budgee.claim_scheduled_job(60)", "SELECT budgee.enqueue_due_jobs()", "SELECT * FROM budgee.scheduled_job_failures()" })
        {
            await using var command = new NpgsqlCommand(sql, runtime);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync())).SqlState);
        }
    }

    private async Task CreateWallet(Guid owner, long cash)
    {
        using var client = fixture.Client(owner);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me")
        { Content = JsonContent.Create(new { availableMinor = cash, bufferMinor = 0, plannedSavingsMinor = 0 }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Schedules created months ago, so their one-year materialization ends before today's horizon.
    private async Task<(Guid Income, Guid Expense, Guid Stopped, Guid Debt)> SeedAgedSchedules(Guid owner)
    {
        await using var db = fixture.RuntimeContext(owner);
        var income = Guid.NewGuid();
        var incomeAnchor = Today.AddDays(-28);
        foreach (var date in Recurrence.Expand(incomeAnchor, Frequency.Weekly, Today.AddDays(300)))
            db.Add(new IncomeEvent { UserId = owner, SourceId = income, Name = "Salary", AmountMinor = 10_000, ExpectedOn = date, AnchorOn = incomeAnchor, Frequency = Frequency.Weekly });
        var expense = Guid.NewGuid();
        var dates = Recurrence.Expand(Today.AddMonths(-2), Frequency.Monthly, Today.AddDays(250));
        foreach (var date in dates)
            db.Add(new Obligation { UserId = owner, SeriesId = expense, Name = "Rent", AmountMinor = 4_000, DueOn = date, Kind = ObligationKind.EssentialExpense });
        var stopped = Guid.NewGuid();
        var stoppedDates = Recurrence.Expand(Today.AddDays(-7), Frequency.Weekly, Today.AddDays(7));
        foreach (var date in stoppedDates)
            db.Add(new Obligation { UserId = owner, SeriesId = stopped, Name = "Gym", AmountMinor = 500, DueOn = date, Kind = ObligationKind.OtherExpense, IsCancelled = date > Today });
        var debt = new Debt { UserId = owner, Name = "Loan", BalanceMinor = 100_000, MinimumMinor = 2_000, NextDueOn = Today.AddDays(-14), Frequency = Frequency.Biweekly };
        db.Add(debt);
        var series = Guid.NewGuid();
        foreach (var date in Recurrence.Expand(Today.AddDays(-14), Frequency.Biweekly, Today.AddDays(200)))
            db.Add(new Obligation { UserId = owner, SeriesId = series, DebtId = debt.Id, Name = "Loan", AmountMinor = 2_000, DueOn = date, Kind = ObligationKind.DebtMinimum });
        await db.SaveChangesAsync();
        return (income, expense, stopped, debt.Id);
    }

    private async Task<(int, int, int, int)> Snapshot(Guid owner)
    {
        await using var db = fixture.RuntimeContext(owner);
        return (await db.Set<IncomeEvent>().CountAsync(), await db.Set<Obligation>().CountAsync(),
            await db.Set<AuditEvent>().CountAsync(a => a.Action != "WeeklyReportGenerated"), await db.Set<Payment>().CountAsync());
    }

    private async Task<Guid> InsertJob(Guid owner, string kind, int maxAttempts = 5)
    {
        var id = Guid.NewGuid();
        await fixture.OwnerSql($"INSERT INTO budgee.scheduled_jobs (\"Id\", \"Kind\", \"DedupKey\", \"UserId\", \"RunOn\", \"MaxAttempts\") " +
            $"VALUES ('{id}', '{kind}', 'test:{id}', '{owner}', CURRENT_DATE, {maxAttempts})");
        return id;
    }

    // Other tests in this class share the queue; finish their ready jobs first.
    private static async Task Drain(ScheduledJobRunner runner)
    {
        await runner.EnqueueDue(CancellationToken.None);
        while (await runner.ProcessNext(CancellationToken.None) is not null) { }
    }

    // Claims this tenant's next job of a kind, finishing anything else that is ready first.
    private static async Task<ClaimedJob> ClaimFor(ScheduledJobRunner runner, Guid owner, string? kind = "recurrence_extension")
    {
        while (await runner.Claim(CancellationToken.None) is { } job)
        {
            if (job.UserId == owner && (kind is null || job.Kind == kind)) return job;
            await runner.Process(job, CancellationToken.None);
        }
        throw new Xunit.Sdk.XunitException("No ready job for this tenant.");
    }

    private async Task<T> Scalar<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}
