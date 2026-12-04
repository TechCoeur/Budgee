using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Application.Shared;
using Budgee.Application.Account;
using Budgee.Domain.Shared;
using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Budgee.Api.Account;

public sealed record DeletionStatus(string Phase);

public sealed class AccountPrivacyService(
    BudgeeDbContext db, ICurrentUser user, IConfiguration config, IHttpClientFactory clients)
{
    public const string NoticeVersion = "2026-12-04-draft-1";

    public async Task<PrivacyConsent?> Consent(CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = "SELECT \"NoticeVersion\", \"AcceptedAt\" FROM budgee.privacy_consents WHERE \"UserId\" = @user";
            Add(command, "user", user.Id);
            await using var reader = await command.ExecuteReaderAsync(ct);
            return await reader.ReadAsync(ct) ? new(reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1)) : null;
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    public async Task<PrivacyConsent> Accept(string version, CancellationToken ct)
    {
        Rules.Require(version == NoticeVersion, "NOTICE_CHANGED", "Review the current privacy notice before continuing.", 409);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO budgee.privacy_consents ("UserId", "NoticeVersion", "AcceptedAt")
            VALUES ({user.Id}, {version}, now())
            ON CONFLICT ("UserId") DO UPDATE SET "NoticeVersion" = EXCLUDED."NoticeVersion",
                "AcceptedAt" = EXCLUDED."AcceptedAt"
            """, ct);
        return (await Consent(ct))!;
    }

    public async Task<string?> Phase(CancellationToken ct)
    {
        var value = await db.Database.SqlQueryRaw<string>("SELECT coalesce(budgee.deletion_phase(), '') AS \"Value\"").SingleAsync(ct);
        return value.Length == 0 ? null : value;
    }

    public async Task<DeletionStatus> RequestDeletion(string email, string password, string confirmation, CancellationToken ct)
    {
        Rules.Require(confirmation == "DELETE", "CONFIRMATION_REQUIRED", "Type DELETE to confirm account deletion.");
        Rules.Require(!string.IsNullOrWhiteSpace(password), "REAUTH_REQUIRED", "Enter your password to confirm.");
        var current = await Phase(ct);
        if (current is not null) return new(current);
        EnsureConfigured();
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthUrl("token?grant_type=password"))
        {
            Content = JsonContent.Create(new { email, password })
        };
        request.Headers.Add("apikey", config["Supabase:AnonKey"]);
        using var response = await clients.CreateClient("supabase-auth").SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new RuleViolation("REAUTH_FAILED", "Could not verify your password. Try again.", 403);
        Rules.Require(response.IsSuccessStatusCode, "REAUTH_UNAVAILABLE", "Could not verify your password right now. Try again later.", 503);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        var providerId = result.RootElement.GetProperty("user").GetProperty("id").GetGuid();
        Rules.Require(providerId == user.Id, "REAUTH_FAILED", "Could not verify this account.", 403);
        var phase = await db.Database.SqlQueryRaw<string>("SELECT budgee.request_account_deletion() AS \"Value\"").SingleAsync(ct);
        return new(phase);
    }

    public bool Configured => Uri.TryCreate(config["Supabase:Url"], UriKind.Absolute, out var url)
        && url.Scheme == "https" && !string.IsNullOrWhiteSpace(config["Supabase:AnonKey"])
        && !string.IsNullOrWhiteSpace(config["Supabase:ServiceRoleKey"])
        && DatabaseConnectionPolicy.IsDeletionWorkerConnectionSafe(
            config.GetConnectionString("DeletionWorker") ?? "", config["ASPNETCORE_ENVIRONMENT"] == "Testing");

    private void EnsureConfigured() => Rules.Require(Configured, "DELETION_UNAVAILABLE",
        "Account deletion is temporarily unavailable. Try again later.", 503);

    private Uri AuthUrl(string relative) => new(new Uri(config["Supabase:Url"]!.TrimEnd('/') + "/auth/v1/"), relative);

    // The claim and state transitions live in the database, so a process restart
    // or a second API instance can pick up the same job without losing it.
    public async Task<bool> ProcessNext(CancellationToken ct)
    {
        if (!Configured) return false;
        Guid id;
        string phase;
        await using var worker = new NpgsqlConnection(config.GetConnectionString("DeletionWorker"));
        await worker.OpenAsync(ct);
        try
        {
            await using var command = worker.CreateCommand();
            command.CommandText = "SELECT \"UserId\", \"Phase\" FROM budgee.claim_account_deletion()";
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return false;
            id = reader.GetGuid(0);
            phase = reader.GetString(1);
        }
        finally { /* The connection stays open for the provider and finalization steps. */ }
        if (phase == "pending")
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, AuthUrl($"admin/users/{id}"));
            request.Headers.Add("apikey", config["Supabase:ServiceRoleKey"]);
            request.Headers.Authorization = new("Bearer", config["Supabase:ServiceRoleKey"]);
            using var response = await clients.CreateClient("supabase-auth").SendAsync(request, ct);
            Rules.Require(response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound,
                "PROVIDER_DELETION_FAILED", "Provider deletion will be retried.", 503);
            await using var mark = new NpgsqlCommand("SELECT budgee.mark_provider_deleted(@id)", worker);
            mark.Parameters.AddWithValue("id", id);
            await mark.ExecuteNonQueryAsync(ct);
        }
        await using var finish = new NpgsqlCommand("SELECT budgee.finish_account_deletion(@id)", worker);
        finish.Parameters.AddWithValue("id", id);
        await finish.ExecuteNonQueryAsync(ct);
        return true;
    }

    private static void Add(System.Data.Common.DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}

public sealed class AccountDeletionWorker(IServiceScopeFactory scopes, ILogger<AccountDeletionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var privacy = scope.ServiceProvider.GetRequiredService<AccountPrivacyService>();
                while (await privacy.ProcessNext(stoppingToken)) { }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                // No provider response body, password, token or account identifier in logs.
                logger.LogWarning("Account deletion retry scheduled after {FailureType}", e.GetType().Name);
            }
            if (!await timer.WaitForNextTickAsync(stoppingToken)) break;
        }
    }
}
