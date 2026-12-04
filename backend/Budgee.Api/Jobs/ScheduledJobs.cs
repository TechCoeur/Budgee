using Budgee.Api.Security;
using Budgee.Application.Planning;
using Budgee.Application.Shared;
using Budgee.Domain.Shared;
using Budgee.Infrastructure.Persistence;
using Npgsql;

namespace Budgee.Api.Jobs;

public sealed record ClaimedJob(Guid Id, string Kind, Guid UserId, DateOnly RunOn, Guid Lease, int Attempts);
public enum JobOutcome { Succeeded, Discarded, Retrying, DeadLettered, LeaseLost }

// BG-33. Queue control (enqueue, claim, finish) runs on the unprivileged background
// worker role through SECURITY DEFINER functions. The tenant work itself runs in a
// fresh DI scope as budgee_api with the job owner's RLS context, through the same
// idempotent, per-user serialized mutation path as API writes, keyed by the job id.
// A retry after a crash or an expired lease therefore replays the stored receipt
// instead of writing twice.
public sealed class ScheduledJobRunner(IConfiguration config, IServiceScopeFactory scopes, ILogger<ScheduledJobRunner> logger)
{
    public const int LeaseSeconds = 120;
    private string Connection => config.GetConnectionString("DeletionWorker") ?? "";

    public bool Configured => config["ScheduledJobs:Enabled"] != "false"
        && DatabaseConnectionPolicy.IsDeletionWorkerConnectionSafe(Connection, config["ASPNETCORE_ENVIRONMENT"] == "Testing");

    public async Task<int> EnqueueDue(CancellationToken ct)
    {
        if (!Configured) return 0;
        await using var worker = new NpgsqlConnection(Connection);
        await worker.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT budgee.enqueue_due_jobs()", worker);
        return (int)(await command.ExecuteScalarAsync(ct))!;
    }

    public async Task<ClaimedJob?> Claim(CancellationToken ct)
    {
        if (!Configured) return null;
        await using var worker = new NpgsqlConnection(Connection);
        await worker.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "SELECT \"Id\", \"Kind\", \"UserId\", \"RunOn\", \"LeaseToken\", \"Attempts\" FROM budgee.claim_scheduled_job(@lease)", worker);
        command.Parameters.AddWithValue("lease", LeaseSeconds);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new(reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2), reader.GetFieldValue<DateOnly>(3), reader.GetGuid(4), reader.GetInt32(5));
    }

    // Returns null when no job was ready.
    public async Task<JobOutcome?> ProcessNext(CancellationToken ct)
    {
        var job = await Claim(ct);
        return job is null ? null : await Process(job, ct);
    }

    public async Task<JobOutcome> Process(ClaimedJob job, CancellationToken ct)
    {
        try
        {
            await Run(job, ct);
        }
        catch (RuleViolation e) when (e.Code == "ACCOUNT_DELETION_PENDING")
        {
            return await Finish(job, "discard_scheduled_job", "ACCOUNT_DELETED", ct) ? JobOutcome.Discarded : LeaseLost(job);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Only a code or exception type: no message, SQL, amount, name or tenant id.
            var code = e is RuleViolation rule ? rule.Code : e.GetType().Name;
            await using var worker = new NpgsqlConnection(Connection);
            await worker.OpenAsync(CancellationToken.None);
            await using var fail = new NpgsqlCommand("SELECT budgee.fail_scheduled_job(@id, @lease, @code)", worker);
            fail.Parameters.AddWithValue("id", job.Id);
            fail.Parameters.AddWithValue("lease", job.Lease);
            fail.Parameters.AddWithValue("code", code.Length > 80 ? code[..80] : code);
            var state = (string)(await fail.ExecuteScalarAsync(CancellationToken.None))!;
            if (state == "dead")
            {
                logger.LogError("Scheduled job dead-lettered: kind {Kind}, job {JobId}, attempts {Attempts}, failure {FailureCode}", job.Kind, job.Id, job.Attempts, code);
                return JobOutcome.DeadLettered;
            }
            if (state == "stale") return LeaseLost(job);
            logger.LogWarning("Scheduled job retry scheduled: kind {Kind}, job {JobId}, attempt {Attempts}, failure {FailureCode}", job.Kind, job.Id, job.Attempts, code);
            return JobOutcome.Retrying;
        }
        return await Finish(job, "complete_scheduled_job", null, ct) ? JobOutcome.Succeeded : LeaseLost(job);
    }

    // Public so tests can reproduce a crash between the tenant commit and finishing the job.
    public async Task Run(ClaimedJob job, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<JobTenant>().Use(job.UserId);
        var store = scope.ServiceProvider.GetRequiredService<IBudgetStore>();
        switch (job.Kind)
        {
            case "recurrence_extension":
                var budget = scope.ServiceProvider.GetRequiredService<BudgetService>();
                await store.Mutate(job.Id, "scheduled:recurrence_extension", () => budget.ExtendRecurringHorizon(ct), ct);
                break;
            case "weekly_report":
                // RunOn is the Monday of the completed local week being reported.
                var reports = scope.ServiceProvider.GetRequiredService<Budgee.Application.Reports.WeeklyReportService>();
                var notices = scope.ServiceProvider.GetRequiredService<Budgee.Application.Reminders.ReminderService>();
                await store.Mutate(job.Id, "scheduled:weekly_report", async () =>
                {
                    var report = await reports.Generate(job.RunOn, ct);
                    await notices.NotifyReportReady(report.Id, ct);
                    return report;
                }, ct);
                break;
            case "daily_reminders":
                var reminders = scope.ServiceProvider.GetRequiredService<Budgee.Application.Reminders.ReminderService>();
                await store.Mutate(job.Id, "scheduled:daily_reminders", () => reminders.CreateDue(ct), ct);
                break;
            default:
                throw new RuleViolation("UNKNOWN_JOB_KIND", "Unsupported scheduled job.");
        }
    }

    private async Task<bool> Finish(ClaimedJob job, string function, string? reason, CancellationToken ct)
    {
        await using var worker = new NpgsqlConnection(Connection);
        await worker.OpenAsync(ct);
        await using var command = new NpgsqlCommand(reason is null
            ? $"SELECT budgee.{function}(@id, @lease)" : $"SELECT budgee.{function}(@id, @lease, @reason)", worker);
        command.Parameters.AddWithValue("id", job.Id);
        command.Parameters.AddWithValue("lease", job.Lease);
        if (reason is not null) command.Parameters.AddWithValue("reason", reason);
        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    private JobOutcome LeaseLost(ClaimedJob job)
    {
        // Another worker reclaimed the job after this lease expired. Its own run replays
        // the same idempotency receipt, so nothing is written twice.
        logger.LogWarning("Scheduled job lease lost: kind {Kind}, job {JobId}", job.Kind, job.Id);
        return JobOutcome.LeaseLost;
    }
}

public sealed class ScheduledJobWorker(ScheduledJobRunner runner, ILogger<ScheduledJobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!runner.Configured)
        {
            logger.LogWarning("Scheduled jobs are disabled: background worker connection is not configured.");
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var created = await runner.EnqueueDue(stoppingToken);
                if (created > 0) logger.LogInformation("Scheduled jobs created: {Count}", created);
                // Bounded batch so one tick cannot monopolize the API process.
                for (var i = 0; i < 100 && await runner.ProcessNext(stoppingToken) is not null; i++) { }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                logger.LogWarning("Scheduled job tick failed: {FailureType}", e.GetType().Name);
            }
            if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
        }
    }
}
