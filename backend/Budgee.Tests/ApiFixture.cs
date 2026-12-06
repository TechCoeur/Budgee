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
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
namespace Budgee.Tests;

public class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private string RuntimeConnection()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.GetConnectionString()) { Username = "budgee_api", Password = "test-only-password" };
        return connection.ConnectionString;
    }
    public string RuntimeConnectionString => RuntimeConnection();
    public string OwnerConnectionString => postgres.GetConnectionString();
    public string WorkerConnection()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.GetConnectionString())
        { Username = "budgee_deletion_worker", Password = "test-only-worker-password" };
        return connection.ConnectionString;
    }
    private readonly RSA rsa = RSA.Create(2048);
    private readonly ECDsa ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public RsaSecurityKey Key => new(rsa) { KeyId = "test-key" };
    public string RuntimePsqlConnection
    {
        get
        {
            var settings = new NpgsqlConnectionStringBuilder(RuntimeConnection());
            return $"host={settings.Host} port={settings.Port} dbname={settings.Database} user={settings.Username} sslmode=disable";
        }
    }
    public ConcurrentQueue<string> Logs { get; } = new();
    // BG-57: tests never call a real AI provider.
    public FakeAiCommentaryClient Ai { get; } = new();
    public async Task InitializeAsync()
    {
        await postgres.StartAsync();
        await using var admin = new NpgsqlConnection(postgres.GetConnectionString()); await admin.OpenAsync();
        await using var command = new NpgsqlCommand(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "database", "bootstrap-role.sql")), admin);
        await command.ExecuteNonQueryAsync();
        command.CommandText = "ALTER ROLE budgee_api PASSWORD 'test-only-password'";
        await command.ExecuteNonQueryAsync();
        command.CommandText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "database", "bootstrap-deletion-worker.sql"));
        await command.ExecuteNonQueryAsync();
        command.CommandText = "ALTER ROLE budgee_deletion_worker PASSWORD 'test-only-worker-password'";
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
            ["AllowedHosts"] = "*",
            // Feature tests use plain sessions; MfaApiTests runs the real second-factor gate.
            ["Security:MfaRequired"] = "false",
            // Deliberately hostile diagnostic config must not expose financial SQL or provider errors.
            ["Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command"] = "Trace",
            ["Logging:LogLevel:Microsoft.EntityFrameworkCore.Update"] = "Trace",
            ["Logging:LogLevel:Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerHandler"] = "Trace",
            ["Logging:LogLevel:Npgsql.Command"] = "Trace"
        }));
        builder.ConfigureLogging(logging => logging.AddProvider(new CaptureLogs(Logs)));
        builder.ConfigureServices(s => s.AddSingleton<Budgee.Application.Planning.IAiCommentaryClient>(Ai));
        builder.ConfigureServices(s => s.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            // Real JWT handler and claim/lifetime validation; only key discovery uses local test keys.
            var configuration = new OpenIdConnectConfiguration { Issuer = "https://test.supabase.co/auth/v1" };
            configuration.SigningKeys.Add(Key);
            configuration.SigningKeys.Add(new ECDsaSecurityKey(ec) { KeyId = "test-es256-key" });
            o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        }));
    }
    public HttpClient Client(Guid? user = null, string audience = "authenticated", string? role = "authenticated", bool expired = false, bool wrongKey = false, bool anonymous = false, string issuer = "https://test.supabase.co/auth/v1", string signingAlgorithm = SecurityAlgorithms.RsaSha256, Action<List<Claim>>? editClaims = null, bool missingExpiry = false, bool future = false)
    {
        var client = CreateClient();
        if (user is null) return client;
        var claims = new List<Claim> { new("sub", user.Value.ToString()), new("is_anonymous", anonymous ? "true" : "false", ClaimValueTypes.Boolean), new("session_id", Guid.NewGuid().ToString()) };
        if (role is not null) claims.Add(new("role", role));
        editClaims?.Invoke(claims);
        using var other = RSA.Create(2048);
        SecurityKey signingKey = signingAlgorithm switch
        {
            SecurityAlgorithms.EcdsaSha256 => new ECDsaSecurityKey(ec) { KeyId = "test-es256-key" },
            SecurityAlgorithms.HmacSha256 => new SymmetricSecurityKey(new byte[32]) { KeyId = "test-legacy-key" },
            _ => wrongKey ? new RsaSecurityKey(other) { KeyId = "test-key" } : Key
        };
        var credentials = new SigningCredentials(signingKey, signingAlgorithm);
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(issuer, audience, claims, future ? now.AddMinutes(5) : now.AddHours(-2), missingExpiry ? null : expired ? now.AddHours(-1) : now.AddMinutes(10), credentials);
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
    public async Task<List<Budgee.Domain.Audit.AuditEvent>> WalletAuditEvents(Guid owner)
    {
        var options = new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(RuntimeConnection()).Options;
        await using var db = new BudgeeDbContext(options, new TestUser(owner));
        return await db.Set<Budgee.Domain.Audit.AuditEvent>()
            .Where(e => e.Action == "WalletPreferencesUpdated" || e.Action == "AvailableCashAdjusted")
            .OrderBy(e => e.CreatedAt).ToListAsync();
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
    public BudgeeDbContext RuntimeContext(Guid owner, int poolSize = 10)
    {
        var connection = new NpgsqlConnectionStringBuilder(RuntimeConnection()) { MaxPoolSize = poolSize };
        return new BudgeeDbContext(new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(connection.ConnectionString)
            .AddInterceptors(new RuntimeSecurityInterceptor()).Options, new TestUser(owner));
    }
    public async Task OwnerSql(string sql)
    {
        await using var connection = new NpgsqlConnection(postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
    private sealed class CaptureLogs(ConcurrentQueue<string> logs) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(categoryName, logs);
        public void Dispose() { }
    }
    private sealed class CaptureLogger(string category, ConcurrentQueue<string> logs) : ILogger
    {
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            logs.Enqueue(category + ": " + formatter(state, exception) + (exception is null ? "" : " " + exception));
    }
}

public sealed class FakeAiCommentaryClient : Budgee.Application.Planning.IAiCommentaryClient
{
    public bool Configured { get; set; } = true;
    public string Model => "fake-model";
    public string? Reply { get; set; } = "You paid steadily this month.";
    public bool Refuse { get; set; }
    public ConcurrentQueue<(string System, string User)> Calls { get; } = new();
    public Task<Budgee.Application.Planning.AiTextResult> Complete(string system, string user, CancellationToken ct)
    {
        Calls.Enqueue((system, user));
        return Task.FromResult(new Budgee.Application.Planning.AiTextResult(Refuse ? null : Reply, Model, Refuse));
    }
}
