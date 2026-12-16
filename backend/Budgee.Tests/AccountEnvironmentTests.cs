using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Budgee.Tests;

public sealed class StagingApiFixture : ApiFixture
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Deployment:IsStaging"] = "true" }));
    }
}

internal static class AccountEnvironmentChecks
{
    public static async Task<bool?> Stamp(ApiFixture fixture, Guid user)
    {
        await using var connection = new NpgsqlConnection(fixture.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT \"IsStaging\" FROM budgee.account_environments WHERE \"UserId\" = @user", connection);
        command.Parameters.AddWithValue("user", user);
        return await command.ExecuteScalarAsync() as bool?;
    }

    public static async Task<string> ErrorCode(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetProperty("code").GetString()!;
}

public sealed class ProductionAccountEnvironmentTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task NewAccountsAreStampedProductionAndStagingAccountsAreRefused()
    {
        var user = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client(user).GetAsync("/api/v1/security/session")).StatusCode);
        Assert.False(await AccountEnvironmentChecks.Stamp(fixture, user));

        var tester = Guid.NewGuid();
        await fixture.OwnerSql($"INSERT INTO budgee.account_environments (\"UserId\", \"IsStaging\") VALUES ('{tester}', true)");
        var refused = await fixture.Client(tester).GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("WRONG_ENVIRONMENT", await AccountEnvironmentChecks.ErrorCode(refused));
        // The security endpoints (sign-in second factor) are refused too, so a code is never sent.
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.Client(tester).GetAsync("/api/v1/security/session")).StatusCode);
        Assert.True(await AccountEnvironmentChecks.Stamp(fixture, tester));
    }

    [Fact]
    public async Task TheRuntimeRoleCannotChangeOrRemoveAStamp()
    {
        var user = Guid.NewGuid();
        await fixture.Client(user).GetAsync("/api/v1/security/session");
        await using var connection = new NpgsqlConnection(fixture.RuntimeConnectionString);
        await connection.OpenAsync();
        await using var tenant = new NpgsqlCommand($"SELECT set_config('budgee.user_id', '{user}', false)", connection);
        await tenant.ExecuteNonQueryAsync();
        foreach (var sql in new[] { "UPDATE budgee.account_environments SET \"IsStaging\" = true", "DELETE FROM budgee.account_environments" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
        }
        Assert.False(await AccountEnvironmentChecks.Stamp(fixture, user));
    }
}

public sealed class StagingAccountEnvironmentTests(StagingApiFixture fixture) : IClassFixture<StagingApiFixture>
{
    [Fact]
    public async Task NewAccountsAreStampedStagingAndProductionAccountsAreRefused()
    {
        var tester = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client(tester).GetAsync("/api/v1/security/session")).StatusCode);
        Assert.True(await AccountEnvironmentChecks.Stamp(fixture, tester));
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client(tester).GetAsync("/api/v1/security/session")).StatusCode);

        var live = Guid.NewGuid();
        await fixture.OwnerSql($"INSERT INTO budgee.account_environments (\"UserId\", \"IsStaging\") VALUES ('{live}', false)");
        var refused = await fixture.Client(live).GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("WRONG_ENVIRONMENT", await AccountEnvironmentChecks.ErrorCode(refused));
        Assert.False(await AccountEnvironmentChecks.Stamp(fixture, live));
    }
}
