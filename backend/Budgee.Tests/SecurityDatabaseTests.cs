using System.Text.Json;
using Budgee.Domain.Audit;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Budgee.Tests;

public sealed class SecurityDatabaseTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static readonly string[] Tables = ["wallets", "income_events", "debts", "obligations", "payments", "audit_events", "mutation_receipts"];
    private static OwnedRecord[] Records(Guid user)
    {
        var debt = new Debt { UserId = user, Name = "Private debt", BalanceMinor = 1000, MinimumMinor = 100 };
        var obligation = new Obligation { UserId = user, DebtId = debt.Id, SeriesId = Guid.NewGuid(), Name = "Private obligation", AmountMinor = 100, DueOn = new(2026, 10, 15) };
        return [new Wallet { UserId = user, AvailableMinor = 5000 },
            new IncomeEvent { UserId = user, SourceId = Guid.NewGuid(), Name = "Private income", AmountMinor = 100, ExpectedOn = new(2026, 10, 15) },
            debt, obligation,
            new Payment { UserId = user, ObligationId = obligation.Id, AmountMinor = 100, ConfirmedAt = DateTimeOffset.UtcNow },
            new AuditEvent { UserId = user, Action = "SecurityFixture", EntityId = obligation.Id, CreatedAt = DateTimeOffset.UtcNow },
            new MutationReceipt { UserId = user, Key = Guid.NewGuid(), Fingerprint = new string('a', 64), ResultJson = "{}" }];
    }
    private async Task<OwnedRecord[]> Seed(Guid user)
    {
        var records = Records(user);
        await using var db = fixture.RuntimeContext(user, 1);
        db.AddRange(records); await db.SaveChangesAsync(); return records;
    }
    private static async Task<object?> Sql(Budgee.Infrastructure.Persistence.BudgeeDbContext db, string sql, params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
        command.Parameters.AddRange(parameters); return await command.ExecuteScalarAsync();
    }

    [Fact]
    public async Task ReusedSingleConnectionAndConcurrentUsersCannotReadOrWriteAnotherTenant()
    {
        var alice = Guid.NewGuid(); var bob = Guid.NewGuid();
        var aliceRecords = await Seed(alice); await Seed(bob);
        int? backend = null;
        foreach (var user in new[] { alice, Guid.Empty, bob, alice, Guid.Empty, bob })
        {
            await using var db = fixture.RuntimeContext(user, 1); await db.Database.OpenConnectionAsync();
            var pid = (int)(await Sql(db, "SELECT pg_backend_pid()"))!;
            backend ??= pid; Assert.Equal(backend, pid);
            Assert.Equal(user.ToString(), await Sql(db, "SELECT current_setting('budgee.user_id')"));
            for (var i = 0; i < Tables.Length; i++)
            {
                Assert.Equal(user == Guid.Empty ? 0L : 1L, await Sql(db, $"SELECT count(*) FROM budgee.{Tables[i]} WHERE \"UserId\" = @user", new NpgsqlParameter("user", user)));
                var foreign = user == alice ? bob : alice;
                Assert.Equal(0L, await Sql(db, $"SELECT count(*) FROM budgee.{Tables[i]} WHERE \"UserId\" = @user", new NpgsqlParameter("user", foreign)));
            }
            Assert.Equal(0L, await Sql(db, "WITH changed AS (UPDATE budgee.wallets SET \"AvailableMinor\" = 0 WHERE \"UserId\" = @user RETURNING 1) SELECT count(*) FROM changed", new NpgsqlParameter("user", user == alice ? bob : alice)));
        }
        await using (var db = fixture.RuntimeContext(bob, 1))
        {
            await db.Database.OpenConnectionAsync();
            for (var i = 0; i < Tables.Length; i++)
            {
                aliceRecords[i].Id = Guid.NewGuid();
                var json = JsonSerializer.Serialize(aliceRecords[i], aliceRecords[i].GetType());
                var error = await Assert.ThrowsAsync<PostgresException>(() => Sql(db,
                    $"INSERT INTO budgee.{Tables[i]} SELECT * FROM json_populate_record(NULL::budgee.{Tables[i]}, @record::json)", new NpgsqlParameter("record", json)));
                Assert.Equal("42501", error.SqlState);
            }
        }
        await Task.WhenAll(Enumerable.Range(0, 12).Select(async i =>
        {
            var user = i % 2 == 0 ? alice : bob;
            await using var db = fixture.RuntimeContext(user, 1);
            var wallets = await db.Set<Wallet>().IgnoreQueryFilters().ToListAsync();
            Assert.Equal(user, Assert.Single(wallets).UserId); Assert.Equal(5000, wallets[0].AvailableMinor);
        }));
    }

    [Theory]
    [InlineData("payments", "\"AmountMinor\" = 1")]
    [InlineData("audit_events", "\"Action\" = 'tampered'")]
    [InlineData("mutation_receipts", "\"ResultJson\" = '{}'")]
    public async Task ImmutableFactsDenyDirectUpdatesDeletesAndTruncation(string table, string update)
    {
        var user = Guid.NewGuid(); await Seed(user);
        await using var db = fixture.RuntimeContext(user); await db.Database.OpenConnectionAsync();
        foreach (var sql in new[] { $"UPDATE budgee.{table} SET {update}", $"DELETE FROM budgee.{table}", $"TRUNCATE budgee.{table}" })
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => Sql(db, sql))).SqlState);
        Assert.Equal(1L, await Sql(db, $"SELECT count(*) FROM budgee.{table} WHERE \"UserId\" = @user", new NpgsqlParameter("user", user)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EverySaveOverloadEnforcesOwnershipAndImmutability(bool async)
    {
        var user = Guid.NewGuid();
        async Task Reject(Action<Budgee.Infrastructure.Persistence.BudgeeDbContext> change, string code)
        {
            await using var db = fixture.RuntimeContext(user); change(db);
            var error = async
                ? await Assert.ThrowsAsync<RuleViolation>(() => db.SaveChangesAsync(false))
                : Assert.Throws<RuleViolation>(() => db.SaveChanges(false));
            Assert.Equal(code, error.Code);
        }
        await Reject(db => db.Add(new Wallet { UserId = Guid.NewGuid() }), "FORBIDDEN");
        await Reject(db => { var wallet = new Wallet { UserId = Guid.NewGuid() }; db.Attach(wallet); wallet.AvailableMinor = 100; }, "FORBIDDEN");
        await using (var db = fixture.RuntimeContext(user))
        {
            var wallet = new Wallet { UserId = user }; db.Attach(wallet); wallet.UserId = Guid.NewGuid();
            if (async) await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            else Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        }
        foreach (var record in Records(user).Where(r => r is Payment or AuditEvent or MutationReceipt))
        {
            await Reject(db => { db.Attach(record); db.Entry(record).State = EntityState.Modified; }, "IMMUTABLE_RECORD");
            await Reject(db => db.Remove(record), "IMMUTABLE_RECORD");
        }
    }

    [Theory]
    [InlineData("ALTER ROLE budgee_api BYPASSRLS", "ALTER ROLE budgee_api NOBYPASSRLS")]
    [InlineData("ALTER ROLE budgee_api SUPERUSER", "ALTER ROLE budgee_api NOSUPERUSER")]
    [InlineData("GRANT pg_read_all_data TO budgee_api", "REVOKE pg_read_all_data FROM budgee_api")]
    [InlineData("GRANT UPDATE ON budgee.payments TO budgee_api", "REVOKE UPDATE ON budgee.payments FROM budgee_api")]
    [InlineData("GRANT UPDATE (\"AmountMinor\") ON budgee.payments TO budgee_api", "REVOKE UPDATE (\"AmountMinor\") ON budgee.payments FROM budgee_api")]
    [InlineData("ALTER TABLE budgee.wallets NO FORCE ROW LEVEL SECURITY", "ALTER TABLE budgee.wallets FORCE ROW LEVEL SECURITY")]
    [InlineData("CREATE POLICY security_test_allow ON budgee.wallets USING (true)", "DROP POLICY security_test_allow ON budgee.wallets")]
    [InlineData("ALTER POLICY tenant_isolation ON budgee.wallets USING (true)", "ALTER POLICY tenant_isolation ON budgee.wallets USING (\"UserId\"::text = current_setting('budgee.user_id', true))")]
    public async Task RuntimeQueriesAndReadinessFailClosedAfterUnsafeRoleOrPolicyChange(string unsafeSql, string repair)
    {
        using var client = fixture.Client(Guid.NewGuid());
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
        await fixture.OwnerSql(unsafeSql);
        try
        {
            await Assert.ThrowsAsync<PostgresException>(() => fixture.OwnerSql(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "database", "verify-runtime.sql"))));
            Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
            Assert.Equal(System.Net.HttpStatusCode.InternalServerError, (await client.GetAsync("/api/v1/me")).StatusCode);
            await using var db = fixture.RuntimeContext(Guid.NewGuid());
            var error = Assert.Throws<InvalidOperationException>(() => db.Set<Wallet>().Any());
            Assert.Contains("Runtime database security checks failed", error.Message);
        }
        finally { await fixture.OwnerSql(repair); }
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }
}
