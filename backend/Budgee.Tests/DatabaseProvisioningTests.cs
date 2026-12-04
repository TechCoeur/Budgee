using Budgee.Application.Shared;
using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Budgee.Tests;

public sealed class DatabaseProvisioningTests
{
    private static string Sql(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "database", name));
    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task ReviewedScriptsAreRepeatablePreserveProviderDataAndEnforceRuntimePrivileges()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        await using var owner = new NpgsqlConnection(postgres.GetConnectionString());
        await owner.OpenAsync();
        await Execute(owner, "CREATE TABLE public.provider_data (value text); INSERT INTO public.provider_data VALUES ('preserve'); CREATE SCHEMA auth; CREATE TABLE auth.provider_users (value text); INSERT INTO auth.provider_users VALUES ('preserve');");
        await Execute(owner, Sql("migration-preflight.sql"));
        await Execute(owner, Sql("bootstrap-role.sql"));
        await Execute(owner, Sql("bootstrap-role.sql"));
        await Execute(owner, "ALTER ROLE budgee_api PASSWORD 'test-only-password'");
        await using var db = new BudgeeDbContext(new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(postgres.GetConnectionString()).Options, new TestUser());
        var script = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        await Execute(owner, script);
        await Execute(owner, Sql("grant-runtime.sql"));
        await Execute(owner, Sql("verify-runtime.sql"));
        var user = Guid.NewGuid();
        await Execute(owner, $"INSERT INTO budgee.wallets (\"Id\",\"UserId\",\"Currency\",\"Timezone\",\"AvailableMinor\",\"BufferMinor\",\"PlannedSavingsMinor\") VALUES ('{Guid.NewGuid()}','{user}','PHP','Asia/Manila',12345,0,0)");
        await Execute(owner, script);
        await Execute(owner, Sql("bootstrap-role.sql"));
        await Execute(owner, Sql("grant-runtime.sql"));
        await Execute(owner, Sql("verify-runtime.sql"));
        await using var count = new NpgsqlCommand("SELECT (SELECT count(*) FROM public.provider_data WHERE value='preserve') + (SELECT count(*) FROM auth.provider_users WHERE value='preserve') + (SELECT count(*) FROM budgee.wallets WHERE \"AvailableMinor\"=12345)", owner);
        Assert.Equal(3L, await count.ExecuteScalarAsync());
        await using var history = new NpgsqlCommand("SELECT to_regclass('public.\"__EFMigrationsHistory\"') IS NULL AND (SELECT count(*) FROM budgee.\"__EFMigrationsHistory\") = 13", owner);
        Assert.Equal(true, await history.ExecuteScalarAsync());

        var runtimeSettings = new NpgsqlConnectionStringBuilder(postgres.GetConnectionString()) { Username = "budgee_api", Password = "test-only-password" };
        await using var runtime = new NpgsqlConnection(runtimeSettings.ConnectionString);
        await runtime.OpenAsync();
        await using var visible = new NpgsqlCommand("SELECT count(*) FROM budgee.wallets", runtime);
        Assert.Equal(0L, await visible.ExecuteScalarAsync());
        await Execute(runtime, $"SELECT set_config('budgee.user_id', '{user}', false)");
        Assert.Equal(1L, await visible.ExecuteScalarAsync());
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => Execute(runtime, "CREATE TABLE budgee.unauthorized (id int)"))).SqlState);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => Execute(runtime, "UPDATE budgee.audit_events SET \"Action\"='tampered'"))).SqlState);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => Execute(runtime, "DELETE FROM budgee.wallets"))).SqlState);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => Execute(runtime, "SELECT * FROM budgee.\"__EFMigrationsHistory\""))).SqlState);
        runtimeSettings.Password = "incorrect-test-password";
        await using var invalid = new NpgsqlConnection(runtimeSettings.ConnectionString);
        Assert.Equal("28P01", (await Assert.ThrowsAsync<PostgresException>(() => invalid.OpenAsync())).SqlState);

        await Execute(owner, "ALTER ROLE budgee_api BYPASSRLS");
        await Assert.ThrowsAsync<PostgresException>(() => Execute(owner, Sql("bootstrap-role.sql")));
        await Assert.ThrowsAsync<PostgresException>(() => Execute(owner, Sql("verify-runtime.sql")));
        await using var unchanged = new NpgsqlCommand("SELECT rolbypassrls FROM pg_roles WHERE rolname='budgee_api'", owner);
        Assert.Equal(true, await unchanged.ExecuteScalarAsync());
    }

    [Fact]
    public async Task LegacyOrUntrackedSchemaFailsPreflightWithoutRemovingData()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        await using var owner = new NpgsqlConnection(postgres.GetConnectionString());
        await owner.OpenAsync();
        await Execute(owner, "CREATE TABLE public.\"__EFMigrationsHistory\" (\"MigrationId\" text); INSERT INTO public.\"__EFMigrationsHistory\" VALUES ('20261010131457_InitialBudget')");
        await Assert.ThrowsAsync<PostgresException>(() => Execute(owner, Sql("migration-preflight.sql")));
        await Execute(owner, "UPDATE public.\"__EFMigrationsHistory\" SET \"MigrationId\"='another-application'; CREATE SCHEMA budgee; CREATE TABLE budgee.existing (value text); INSERT INTO budgee.existing VALUES ('preserve')");
        await Assert.ThrowsAsync<PostgresException>(() => Execute(owner, Sql("migration-preflight.sql")));
        await using var data = new NpgsqlCommand("SELECT value FROM budgee.existing", owner);
        Assert.Equal("preserve", await data.ExecuteScalarAsync());
    }

    private sealed class TestUser : ICurrentUser { public Guid Id => Guid.Empty; }
}
