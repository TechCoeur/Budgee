using System.Security.Claims;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using Budgee.Application.Shared;
using Budgee.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.PostgreSql;
using Npgsql;
namespace Budgee.Tests;

public sealed class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private string RuntimeConnection()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.GetConnectionString()) { Username = "budgee_api", Password = "test-only-password" };
        return connection.ConnectionString;
    }
    private readonly RSA rsa = RSA.Create(2048);
    private readonly ECDsa ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public RsaSecurityKey Key => new(rsa) { KeyId = "test-key" };
    public async Task InitializeAsync()
    {
        await postgres.StartAsync();
        await using var admin = new NpgsqlConnection(postgres.GetConnectionString()); await admin.OpenAsync();
        await using var command = new NpgsqlCommand(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "database", "bootstrap-role.sql")), admin);
        await command.ExecuteNonQueryAsync();
        command.CommandText = "ALTER ROLE budgee_api PASSWORD 'test-only-password'";
        await command.ExecuteNonQueryAsync();
        var options = new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(postgres.GetConnectionString()).Options;
        await using var db = new BudgeeDbContext(options, new TestUser(Guid.Empty)); await db.Database.MigrateAsync();
    }
    Task IAsyncLifetime.DisposeAsync() => Cleanup();
    private async Task Cleanup() { await base.DisposeAsync(); await postgres.DisposeAsync(); rsa.Dispose(); ec.Dispose(); }
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Supabase:Url"] = "https://test.supabase.co",
            ["ConnectionStrings:Budgee"] = RuntimeConnection(),
            ["AllowedHosts"] = "*"
        }));
        builder.ConfigureServices(s => s.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            // Real JWT handler and claim/lifetime validation; only key discovery uses local test keys.
            var configuration = new OpenIdConnectConfiguration { Issuer = "https://test.supabase.co/auth/v1" };
            configuration.SigningKeys.Add(Key);
            configuration.SigningKeys.Add(new ECDsaSecurityKey(ec) { KeyId = "test-es256-key" });
            o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        }));
    }
    public HttpClient Client(Guid? user = null, string audience = "authenticated", string? role = "authenticated", bool expired = false, bool wrongKey = false, bool anonymous = false, string issuer = "https://test.supabase.co/auth/v1", string signingAlgorithm = SecurityAlgorithms.RsaSha256)
    {
        var client = CreateClient();
        if (user is null) return client;
        var claims = new List<Claim> { new("sub", user.Value.ToString()), new("is_anonymous", anonymous ? "true" : "false") };
        if (role is not null) claims.Add(new("role", role));
        using var other = RSA.Create(2048);
        SecurityKey signingKey = signingAlgorithm switch
        {
            SecurityAlgorithms.EcdsaSha256 => new ECDsaSecurityKey(ec) { KeyId = "test-es256-key" },
            SecurityAlgorithms.HmacSha256 => new SymmetricSecurityKey(new byte[32]) { KeyId = "test-legacy-key" },
            _ => wrongKey ? new RsaSecurityKey(other) { KeyId = "test-key" } : Key
        };
        var credentials = new SigningCredentials(signingKey, signingAlgorithm);
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(issuer, audience, claims, now.AddHours(-2), expired ? now.AddHours(-1) : now.AddMinutes(10), credentials);
        client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }
    public async Task CheckOwnershipConstraint(Guid owner, Guid foreignObligation)
    {
        var options = new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(RuntimeConnection()).Options;
        await using var db = new BudgeeDbContext(options, new TestUser(owner));
        Assert.Null(await db.Set<Budgee.Domain.Obligations.Obligation>().IgnoreQueryFilters().SingleOrDefaultAsync(o => o.Id == foreignObligation));
        db.Add(new Budgee.Domain.Obligations.Payment { UserId = owner, ObligationId = foreignObligation, AmountMinor = 1, ConfirmedAt = DateTimeOffset.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
    public async Task<int> PaymentAuditCount(Guid owner)
    {
        var options = new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(RuntimeConnection()).Options;
        await using var db = new BudgeeDbContext(options, new TestUser(owner));
        return await db.Set<Budgee.Domain.Audit.AuditEvent>().CountAsync(e => e.Action == "PaymentConfirmed");
    }
    public async Task ReapplyMigrations()
    {
        var options = new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(postgres.GetConnectionString()).Options;
        await using var db = new BudgeeDbContext(options, new TestUser(Guid.Empty));
        await db.Database.MigrateAsync();
    }
    public async Task<(int Audits, int Receipts)> ChangeRecordCounts(Guid owner)
    {
        var options = new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(RuntimeConnection()).Options;
        await using var db = new BudgeeDbContext(options, new TestUser(owner));
        return (await db.Set<Budgee.Domain.Audit.AuditEvent>().CountAsync(),
            await db.Set<Budgee.Domain.Audit.MutationReceipt>().CountAsync());
    }
    public async Task FailMutationDuringSave(Guid owner, Guid obligationId, Guid key)
    {
        var user = new TestUser(owner);
        var options = new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(RuntimeConnection()).Options;
        await using var db = new BudgeeDbContext(options, user);
        var store = new BudgetStore(db, user);
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => store.Mutate(key, new string('f', 64), async () =>
        {
            var wallet = await db.Set<Budgee.Domain.Identity.Wallet>().SingleAsync();
            wallet.AvailableMinor -= 100;
            // Persist the cash update inside Mutate's transaction before triggering the later failure.
            Assert.Equal(1, await db.SaveChangesAsync());
            // Inject a database CHECK failure after changing tracked cash to exercise transaction rollback.
            var payment = new Budgee.Domain.Obligations.Payment
            {
                UserId = owner, ObligationId = obligationId, AmountMinor = -1, ConfirmedAt = DateTimeOffset.UtcNow
            };
            store.Add(payment);
            store.Add(new Budgee.Domain.Audit.AuditEvent
            {
                UserId = owner, Action = "RollbackFixture", EntityId = payment.Id, CreatedAt = DateTimeOffset.UtcNow
            });
            return new Budgee.Application.Planning.MutationResult(payment.Id);
        }));
        var postgresError = Assert.IsType<PostgresException>(failure.InnerException);
        Assert.Equal("23514", postgresError.SqlState);
        Assert.Equal("payment_amount", postgresError.ConstraintName);
    }
    private sealed class TestUser(Guid id) : ICurrentUser { public Guid Id => id; }
}
