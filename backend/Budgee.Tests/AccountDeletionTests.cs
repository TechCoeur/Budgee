using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Budgee.Api.Account;
using Budgee.Application.Shared;
using Budgee.Domain.Shared;
using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Budgee.Tests;

public sealed class AccountDeletionTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task RecentPasswordVerificationMustMatchTheBearerOwnerBeforeJobCreation()
    {
        var owner = Guid.NewGuid();
        await using var db = new BudgeeDbContext(
            new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(fixture.RuntimeConnectionString).Options,
            new Current(owner));
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Supabase:Url"] = "https://test.supabase.co",
            ["Supabase:AnonKey"] = "test-public-key",
            ["Supabase:ServiceRoleKey"] = "test-backend-only-key",
            ["ConnectionStrings:DeletionWorker"] = fixture.WorkerConnection(),
            ["ASPNETCORE_ENVIRONMENT"] = "Testing"
        }).Build();
        var privacy = new AccountPrivacyService(db, new Current(owner), settings, new AuthFactory(owner));

        Assert.Equal("CONFIRMATION_REQUIRED", (await Assert.ThrowsAsync<RuleViolation>(() =>
            privacy.RequestDeletion("owner@example.test", "valid", "CANCEL", CancellationToken.None))).Code);
        Assert.Equal("REAUTH_FAILED", (await Assert.ThrowsAsync<RuleViolation>(() =>
            privacy.RequestDeletion("owner@example.test", "bad", "DELETE", CancellationToken.None))).Code);
        Assert.Equal("REAUTH_FAILED", (await Assert.ThrowsAsync<RuleViolation>(() =>
            privacy.RequestDeletion("owner@example.test", "foreign", "DELETE", CancellationToken.None))).Code);
        Assert.Null(await privacy.Phase(CancellationToken.None));
        Assert.Equal("pending", (await privacy.RequestDeletion("owner@example.test", "valid", "DELETE", CancellationToken.None)).Phase);
        // Complete this test's job so the next case can claim its own job.
        await using var worker = new NpgsqlConnection(fixture.WorkerConnection());
        await worker.OpenAsync();
        await using (var mark = new NpgsqlCommand("SELECT budgee.mark_provider_deleted(@id)", worker))
        {
            mark.Parameters.AddWithValue("id", owner);
            await mark.ExecuteNonQueryAsync();
        }
        await using (var finish = new NpgsqlCommand("SELECT budgee.finish_account_deletion(@id)", worker))
        {
            finish.Parameters.AddWithValue("id", owner);
            await finish.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task CancelDoesNotCreateJob_ConfirmedJobBlocksWritesAndWorkerRemovesOnlyOwner()
    {
        var owner = Guid.NewGuid();
        var neighbor = Guid.NewGuid();
        using var alice = fixture.Client(owner);
        using var bob = fixture.Client(neighbor);
        using var original = await WriteWallet(alice, 1200);
        using var other = await WriteWallet(bob, 3400);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        using (var report = new HttpRequestMessage(HttpMethod.Post, "/api/v1/reports/weekly/latest") { Content = JsonContent.Create(new { }) })
        {
            report.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.OK, (await alice.SendAsync(report)).StatusCode);
        }

        // Opening information and cancelling causes no request or data mutation.
        Assert.Equal("active", (await alice.GetFromJsonAsync<Status>("/api/v1/me/deletion"))!.Phase);
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync("/api/v1/me")).StatusCode);

        await using var runtime = new NpgsqlConnection(fixture.RuntimeConnectionString);
        await runtime.OpenAsync();
        await using (var context = new NpgsqlCommand("SELECT set_config('budgee.user_id', @id, false)", runtime))
        {
            context.Parameters.AddWithValue("id", owner.ToString());
            await context.ExecuteNonQueryAsync();
        }
        await using (var request = new NpgsqlCommand("SELECT budgee.request_account_deletion()", runtime))
            Assert.Equal("pending", (string?)await request.ExecuteScalarAsync());
        Assert.Equal("pending", (await alice.GetFromJsonAsync<Status>("/api/v1/me/deletion"))!.Phase);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.GetAsync("/api/v1/me")).StatusCode);
        using var denied = await WriteWallet(alice, 2000);
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync("/api/v1/me")).StatusCode);
        await using (var forbidden = new NpgsqlCommand("SELECT * FROM budgee.claim_account_deletion()", runtime))
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => forbidden.ExecuteNonQueryAsync())).SqlState);

        var plannedDebt = Guid.NewGuid();
        await using var worker = new NpgsqlConnection(fixture.WorkerConnection());
        await worker.OpenAsync();
        await fixture.OwnerSql($"INSERT INTO budgee.milestones (\"Id\", \"Code\", \"DedupKey\", \"EarnedOn\", \"CreatedAt\", \"UserId\") VALUES (gen_random_uuid(), 'on_time_payments', 'on_time_payments:1', CURRENT_DATE, now(), '{owner}'); " +
            $"INSERT INTO budgee.milestone_settings (\"Id\", \"Enabled\", \"UpdatedAt\", \"UserId\") VALUES (gen_random_uuid(), false, now(), '{owner}'); " +
            $"INSERT INTO budgee.auth_sessions (\"SessionId\", \"UserId\", \"Factor\", \"VerifiedAt\", \"ExpiresAt\") VALUES (gen_random_uuid(), '{owner}', 'email', now(), now() + interval '15 days'); " +
            $"INSERT INTO budgee.mfa_challenges (\"Id\", \"UserId\", \"SessionId\", \"Factor\", \"Salt\", \"CodeHash\", \"CreatedAt\", \"ExpiresAt\") VALUES (gen_random_uuid(), '{owner}', gen_random_uuid(), 'email', decode(repeat('00', 16), 'hex'), decode(repeat('00', 32), 'hex'), now(), now()); " +
            $"INSERT INTO budgee.user_security (\"UserId\", \"PinPromptedAt\") VALUES ('{owner}', now()); " +
            $"INSERT INTO budgee.debts (\"Id\", \"Name\", \"Type\", \"BalanceMinor\", \"MinimumMinor\", \"NextDueOn\", \"Frequency\", \"EndFeeReplacesLast\", \"UserId\") VALUES ('{plannedDebt}', 'Loan', 'Loan', 100000, 1000, CURRENT_DATE, 4, false, '{owner}'); " +
            $"INSERT INTO budgee.planned_payments (\"Id\", \"Name\", \"DebtId\", \"TargetMinor\", \"TargetOn\", \"StartOn\", \"Mode\", \"Status\", \"CreatedAt\", \"UserId\") VALUES (gen_random_uuid(), 'Pay Loan', '{plannedDebt}', 50000, CURRENT_DATE, CURRENT_DATE, 0, 0, now(), '{owner}'); " +
            $"INSERT INTO budgee.ai_consents (\"Id\", \"ConsentVersion\", \"AcceptedAt\", \"UsageCount\", \"UserId\") VALUES (gen_random_uuid(), 'v1', now(), 0, '{owner}');");
        await using (var claim = new NpgsqlCommand("SELECT \"UserId\" FROM budgee.claim_account_deletion()", worker))
            Assert.Equal(owner, (Guid)(await claim.ExecuteScalarAsync())!);
        await using (var mark = new NpgsqlCommand("SELECT budgee.mark_provider_deleted(@id)", worker))
        {
            mark.Parameters.AddWithValue("id", owner);
            await mark.ExecuteNonQueryAsync();
        }
        await using (var finish = new NpgsqlCommand("SELECT budgee.finish_account_deletion(@id)", worker))
        {
            finish.Parameters.AddWithValue("id", owner);
            await finish.ExecuteNonQueryAsync();
            await finish.ExecuteNonQueryAsync();
        }
        Assert.Equal("completed", (await alice.GetFromJsonAsync<Status>("/api/v1/me/deletion"))!.Phase);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.GetAsync("/api/v1/me")).StatusCode);
        await using (var count = new NpgsqlCommand("SELECT count(*) FROM budgee.wallets WHERE \"UserId\" = @id", runtime))
        {
            count.Parameters.AddWithValue("id", owner);
            Assert.Equal(0L, (long)(await count.ExecuteScalarAsync())!);
        }
        await using (var owner_ = new NpgsqlConnection(fixture.OwnerConnectionString))
        {
            await owner_.OpenAsync();
            await using var reports = new NpgsqlCommand("SELECT count(*) FROM budgee.weekly_reports WHERE \"UserId\" = @id", owner_);
            reports.Parameters.AddWithValue("id", owner);
            Assert.Equal(0L, (long)(await reports.ExecuteScalarAsync())!);
            await using var milestones = new NpgsqlCommand("SELECT (SELECT count(*) FROM budgee.milestones WHERE \"UserId\" = @id) + (SELECT count(*) FROM budgee.milestone_settings WHERE \"UserId\" = @id)", owner_);
            milestones.Parameters.AddWithValue("id", owner);
            Assert.Equal(0L, (long)(await milestones.ExecuteScalarAsync())!);
            await using var planned = new NpgsqlCommand("SELECT (SELECT count(*) FROM budgee.planned_payments WHERE \"UserId\" = @id) + (SELECT count(*) FROM budgee.debts WHERE \"UserId\" = @id) + (SELECT count(*) FROM budgee.ai_consents WHERE \"UserId\" = @id)", owner_);
            planned.Parameters.AddWithValue("id", owner);
            Assert.Equal(0L, (long)(await planned.ExecuteScalarAsync())!);
            await using var logins = new NpgsqlCommand("SELECT (SELECT count(*) FROM budgee.auth_sessions WHERE \"UserId\" = @id) + (SELECT count(*) FROM budgee.mfa_challenges WHERE \"UserId\" = @id) + (SELECT count(*) FROM budgee.user_security WHERE \"UserId\" = @id) + (SELECT count(*) FROM budgee.account_environments WHERE \"UserId\" = @id)", owner_);
            logins.Parameters.AddWithValue("id", owner);
            Assert.Equal(0L, (long)(await logins.ExecuteScalarAsync())!);
        }
        var bobWallet = await bob.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/me");
        Assert.Equal(3400, bobWallet.GetProperty("availableMinor").GetInt64());
    }

    private sealed record Status(string Phase);
    private sealed record Current(Guid Id) : ICurrentUser;

    private sealed class AuthFactory(Guid owner) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new AuthHandler(owner));
    }

    private sealed class AuthHandler(Guid owner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var input = await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct);
            var password = input.GetProperty("password").GetString();
            if (password == "bad") return new(HttpStatusCode.BadRequest);
            var id = password == "foreign" ? Guid.NewGuid() : owner;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { user = new { id } }) };
        }
    }

    private static async Task<HttpResponseMessage> WriteWallet(HttpClient client, long cash)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me")
        { Content = JsonContent.Create(new { availableMinor = cash, bufferMinor = 0, plannedSavingsMinor = 0 }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }
}
