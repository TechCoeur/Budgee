using Budgee.Application.Shared;
using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Budgee.Tests;

public sealed class MigrationUpgradeTests
{
    private sealed class MigrationUser : ICurrentUser { public Guid Id => Guid.Empty; }

    [Fact]
    public async Task ExistingFinancialFactsSurviveReleaseOneMigration()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        await using (var admin = new NpgsqlConnection(postgres.GetConnectionString()))
        {
            await admin.OpenAsync();
            await using var role = new NpgsqlCommand("CREATE ROLE budgee_api LOGIN PASSWORD 'test-only-password' NOSUPERUSER NOBYPASSRLS", admin);
            await role.ExecuteNonQueryAsync();
        }
        var options = new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(postgres.GetConnectionString()).Options;
        await using var db = new BudgeeDbContext(options, new MigrationUser());
        await db.GetService<IMigrator>().MigrateAsync("20261010131532_TenantIsolation");
        var owner = Guid.NewGuid(); var debt = Guid.NewGuid(); var obligation = Guid.NewGuid(); var payment = Guid.NewGuid();
        var due = new DateOnly(2026, 11, 20); var confirmed = new DateTimeOffset(2026, 11, 10, 17, 0, 0, TimeSpan.Zero);
        await using (var connection = new NpgsqlConnection(postgres.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("""
                INSERT INTO budgee.debts ("Id", "UserId", "Name", "BalanceMinor", "MinimumMinor", "AnnualRateBps")
                VALUES (@debt, @owner, 'Existing debt', 10000, 1000, 0);
                INSERT INTO budgee.obligations ("Id", "UserId", "SeriesId", "Name", "Kind", "AmountMinor", "PaidMinor", "ReservedMinor", "DueOn", "DebtId")
                VALUES (@obligation, @owner, @series, 'Existing debt', 1, 1000, 500, 0, @due, @debt);
                INSERT INTO budgee.payments ("Id", "UserId", "ObligationId", "AmountMinor", "ConfirmedAt")
                VALUES (@payment, @owner, @obligation, 500, @confirmed);
                """, connection);
            command.Parameters.AddWithValue("debt", debt); command.Parameters.AddWithValue("owner", owner);
            command.Parameters.AddWithValue("series", Guid.NewGuid()); command.Parameters.AddWithValue("obligation", obligation);
            command.Parameters.AddWithValue("payment", payment); command.Parameters.AddWithValue("due", due);
            command.Parameters.AddWithValue("confirmed", confirmed);
            await command.ExecuteNonQueryAsync();
        }
        await db.Database.MigrateAsync();
        await using (var connection = new NpgsqlConnection(postgres.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("""
                SELECT p."ActualOn", d."NextDueOn", d."Type", o."Category", p."AmountMinor", o."PaidMinor"
                FROM budgee.payments p JOIN budgee.obligations o ON o."Id" = p."ObligationId"
                JOIN budgee.debts d ON d."Id" = o."DebtId" WHERE p."Id" = @payment
                """, connection);
            command.Parameters.AddWithValue("payment", payment);
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(new DateOnly(2026, 11, 11), reader.GetFieldValue<DateOnly>(0));
            Assert.Equal(due, reader.GetFieldValue<DateOnly>(1));
            Assert.Equal("Other", reader.GetString(2)); Assert.Equal("Other", reader.GetString(3));
            Assert.Equal(500, reader.GetInt64(4)); Assert.Equal(500, reader.GetInt64(5));
        }
    }
}
