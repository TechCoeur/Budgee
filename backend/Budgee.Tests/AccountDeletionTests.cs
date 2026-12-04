using System.Net;
using System.Net.Http.Json;
using Npgsql;

namespace Budgee.Tests;

public sealed class AccountDeletionTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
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

        await using var worker = new NpgsqlConnection(fixture.WorkerConnection());
        await worker.OpenAsync();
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
        var bobWallet = await bob.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/me");
        Assert.Equal(3400, bobWallet.GetProperty("availableMinor").GetInt64());
    }

    private sealed record Status(string Phase);

    private static async Task<HttpResponseMessage> WriteWallet(HttpClient client, long cash)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me")
        { Content = JsonContent.Create(new { availableMinor = cash, bufferMinor = 0, plannedSavingsMinor = 0 }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }
}
