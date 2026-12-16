using System.Threading.RateLimiting;
using Budgee.Api.Endpoints;
using Budgee.Api.Account;
using Budgee.Api.Security;
using Budgee.Application.Account;
using Budgee.Application.Planning;
using Budgee.Application.Shared;
using Budgee.Domain.Shared;
using Budgee.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
// Provider/framework diagnostics can contain SQL, token validation data or exception details.
builder.Services.PostConfigure<LoggerFilterOptions>(options =>
{
    foreach (var category in new[] { "Microsoft.EntityFrameworkCore", "Npgsql", "Microsoft.AspNetCore.Authentication.JwtBearer" })
    {
        // A more specific deployment log setting must not re-enable sensitive diagnostics.
        for (var i = options.Rules.Count - 1; i >= 0; i--)
            if (options.Rules[i].CategoryName?.StartsWith(category, StringComparison.Ordinal) == true) options.Rules.RemoveAt(i);
        options.Rules.Add(new LoggerFilterRule(null, category, LogLevel.None, null));
    }
});
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 16 * 1024);
builder.Services.AddOptions<SupabaseSettings>().BindConfiguration("Supabase")
    .Validate(s => Uri.TryCreate(s.Url, UriKind.Absolute, out var url) && url.Scheme == "https" && url.AbsolutePath == "/" && string.IsNullOrEmpty(url.Query) && string.IsNullOrEmpty(url.Fragment) && string.IsNullOrEmpty(url.UserInfo), "Set Supabase__Url to your HTTPS project origin.")
    .ValidateOnStart();
builder.Services.AddOptions<DatabaseSettings>().BindConfiguration("ConnectionStrings")
    .Validate(s => !string.IsNullOrWhiteSpace(s.Budgee), "Set ConnectionStrings__Budgee.")
    .Validate(s => DatabaseConnectionPolicy.IsRuntimeConnectionSafe(s.Budgee, builder.Environment.IsEnvironment("Testing")),
        "Use budgee_api on a direct/session endpoint with SSL Mode=VerifyFull outside loopback; keep connection reset enabled and multiplexing disabled.")
    .ValidateOnStart();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddCors(options => options.AddPolicy("BudgeePwa", policy =>
    // Production PWA origin (custom domain), plus the original Cloudflare Pages address so
    // installed Home Screen copies keep working until users reopen Budgee on the new domain.
    policy.WithOrigins("https://budgeeapp.techcoeur.com", "https://budgee-1be.pages.dev")
        .AllowAnyHeader()
        .AllowAnyMethod()));
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<IConfiguration>((o, config) =>
{
    var issuer = new Uri(config["Supabase:Url"]!).GetLeftPart(UriPartial.Authority) + "/auth/v1";
    o.MapInboundClaims = false; o.IncludeErrorDetails = false; o.SaveToken = false;
    o.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(issuer + "/.well-known/jwks.json",
        new SupabaseJwksRetriever(issuer), new HttpDocumentRetriever { RequireHttps = true });
    o.TokenValidationParameters = new()
    {
        ValidateIssuer = true,
        ValidIssuer = issuer,
        ValidateAudience = true,
        ValidAudience = "authenticated",
        ValidateLifetime = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ValidateIssuerSigningKey = true,
        ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.RsaSha256],
        ClockSkew = TimeSpan.FromSeconds(30)
    };
    o.Events = new JwtBearerEvents
    {
        OnTokenValidated = ctx =>
    {
        if (!RegisteredSession.IsValid(ctx.Principal))
            ctx.Fail("A registered user session is required.");
        return Task.CompletedTask;
    }
    };
});
var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
builder.Services.AddAuthorization(o => { o.DefaultPolicy = policy; o.FallbackPolicy = policy; });
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<JobTenant>();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddDbContext<BudgeeDbContext>((sp, o) => o
    .UseNpgsql(WarmPool(sp.GetRequiredService<IConfiguration>().GetConnectionString("Budgee")!))
    .AddInterceptors(new RuntimeSecurityInterceptor()));
builder.Services.AddScoped<IBudgetStore, BudgetStore>();
builder.Services.AddScoped<AccountExportService>();
builder.Services.AddScoped<AccountPrivacyService>();
builder.Services.AddOptions<DeploymentSettings>().BindConfiguration("Deployment")
    .Validate(d => !d.IsStaging || !builder.Environment.IsProduction(), "Deployment__IsStaging=true is only for the staging API, not ASPNETCORE_ENVIRONMENT=Production.")
    .ValidateOnStart();
builder.Services.AddOptions<SecuritySettings>().BindConfiguration("Security")
    .Validate(s => s.MfaRequired || builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"),
        "Login MFA can only be turned off in Development or Testing.")
    .ValidateOnStart();
// Login codes go out by SMTP (default) or the Gmail API over HTTPS (Mail__Provider=gmail), for
// hosts such as Render's free plan that block outbound SMTP ports.
static string MailProvider(IConfiguration config) => (config["Mail:Provider"] ?? "smtp").Trim().ToLowerInvariant();
static bool CodesRequired(IConfiguration config) => config.GetValue("Security:MfaRequired", true);
builder.Services.AddOptions<SmtpSettings>().BindConfiguration("Smtp")
    .Validate<IConfiguration>((smtp, config) => MailProvider(config) is "smtp" or "gmail", "Set Mail__Provider to smtp or gmail.")
    .Validate<IConfiguration>((smtp, config) => !CodesRequired(config) || MailProvider(config) != "smtp" || smtp.Complete,
        "Login codes need Smtp__Host, Smtp__Port, Smtp__Username, Smtp__Password and Smtp__From.")
    .ValidateOnStart();
builder.Services.AddOptions<GmailSettings>().BindConfiguration("Gmail")
    .Validate<IConfiguration>((gmail, config) => !CodesRequired(config) || MailProvider(config) != "gmail" || gmail.Complete,
        "Login codes by Gmail API need Gmail__ClientId, Gmail__ClientSecret, Gmail__RefreshToken and Gmail__From.")
    .ValidateOnStart();
builder.Services.AddHttpClient(GmailLoginCodeSender.ClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<SmtpLoginCodeSender>();
builder.Services.AddSingleton<GmailLoginCodeSender>();
builder.Services.AddSingleton<ILoginCodeSender>(sp => MailProvider(sp.GetRequiredService<IConfiguration>()) == "gmail"
    ? sp.GetRequiredService<GmailLoginCodeSender>()
    : sp.GetRequiredService<SmtpLoginCodeSender>());
builder.Services.AddScoped<SessionSecurityService>();
builder.Services.AddHttpClient("supabase-auth", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHostedService<AccountDeletionWorker>();
builder.Services.AddSingleton<Budgee.Api.Jobs.ScheduledJobRunner>();
builder.Services.AddHostedService<Budgee.Api.Jobs.ScheduledJobWorker>();
builder.Services.AddScoped<BudgetService>();
builder.Services.AddScoped<Budgee.Application.Cards.CardService>();
builder.Services.AddScoped<Budgee.Application.Planning.DebtPaymentService>();
// BG-57: optional AI commentary; unavailable unless Ai__AnthropicApiKey is set.
builder.Services.AddSingleton<Budgee.Application.Planning.IAiCommentaryClient>(sp =>
    string.IsNullOrWhiteSpace(sp.GetRequiredService<IConfiguration>()["Ai:AnthropicApiKey"])
        ? new Budgee.Application.Planning.UnconfiguredAiCommentaryClient()
        : ActivatorUtilities.CreateInstance<Budgee.Api.Ai.AnthropicCommentaryClient>(sp));
builder.Services.AddScoped<Budgee.Application.Planning.DebtCommentaryService>();
builder.Services.AddScoped<PlanService>();
builder.Services.AddScoped<Budgee.Application.Reports.WeeklyReportService>();
builder.Services.AddScoped<Budgee.Application.Reminders.ReminderService>();
builder.Services.AddScoped<Budgee.Application.Savings.SavingsService>();
builder.Services.AddScoped<Budgee.Application.Milestones.MilestoneService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.OnRejected = async (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retry.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await context.HttpContext.Response.WriteAsJsonAsync(new { error = new { code = "RATE_LIMITED", message = "Too many requests. Try again shortly.", requestId = context.HttpContext.TraceIdentifier } }, ct);
    };
    o.AddPolicy("user", context => RateLimitPartition.GetFixedWindowLimiter(context.User.FindFirst("sub")?.Value ?? "unauthenticated",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("simulation", context => RateLimitPartition.GetFixedWindowLimiter(context.User.FindFirst("sub")?.Value ?? "unauthenticated",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
app.Use(async (context, next) =>
{
    var started = System.Diagnostics.Stopwatch.GetTimestamp();
    var operation = context.GetEndpoint()?.DisplayName ?? "unmatched";
    context.Response.Headers["X-Request-Id"] = context.TraceIdentifier;
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    try { await next(context); }
    catch (RuleViolation e)
    {
        app.Logger.LogWarning("Business request failed: {Code}, operation {Operation}, request {RequestId}", e.Code, operation, context.TraceIdentifier);
        context.Response.StatusCode = e.Status;
        await context.Response.WriteAsJsonAsync(new { error = new { code = e.Code, message = e.Message, requestId = context.TraceIdentifier } });
    }
    catch (Exception e) when (e is not OperationCanceledException)
    {
        // Never include exception text, connection strings, SQL, request bodies, or financial amounts in logs.
        // Type names, the failing code location and PostgreSQL SQLSTATE/constraint/table names are safe diagnostics.
        var postgresError = FindPostgresException(e);
        app.Logger.LogError(
            "Request failed: {ExceptionType}, inner {InnerExceptionType}, at {Site}, PostgreSQL SQLSTATE {SqlState} constraint {Constraint} table {Table}, operation {Operation}, request {RequestId}",
            e.GetType().Name, e.InnerException?.GetType().Name ?? "none", FailureSite(e),
            postgresError?.SqlState ?? "n/a", postgresError?.ConstraintName ?? "n/a", postgresError?.TableName ?? "n/a",
            operation, context.TraceIdentifier);
        context.Response.StatusCode = 500;
        await context.Response.WriteAsJsonAsync(new { error = new { code = "SERVER_ERROR", message = "Something went wrong. Try again.", requestId = context.TraceIdentifier } });
    }
    finally
    {
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        app.Logger.LogInformation("HTTP request completed: {Operation}, status {StatusCode}, elapsedMs {ElapsedMilliseconds}, request {RequestId}",
            operation, context.Response.StatusCode, Math.Round(elapsed, 1), context.TraceIdentifier);
        if (elapsed >= 1000)
            app.Logger.LogWarning("Slow request: {Operation}, status {StatusCode}, elapsedMs {ElapsedMilliseconds}, request {RequestId}",
                operation, context.Response.StatusCode, Math.Round(elapsed, 1), context.TraceIdentifier);
    }
});
// Most requests stay under the 16 KB body limit. Only writes that carry one private JPEG/PNG
// (2 MB, about 2.7 MB as base64 JSON) may be larger.
var imageUploads = new System.Text.RegularExpressions.Regex(
    "^/api/v1/(cards/[0-9a-fA-F-]{36}/entries|debts/[0-9a-fA-F-]{36}/payments)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
app.Use((context, next) =>
{
    if (HttpMethods.IsPost(context.Request.Method) && imageUploads.IsMatch(context.Request.Path.Value ?? "") &&
        context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        limit.MaxRequestBodySize = 3 * 1024 * 1024;
    return next(context);
});
app.UseCors("BudgeePwa");
app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated != true || !context.Request.Path.StartsWithSegments("/api/v1"))
    {
        await next(context);
        return;
    }
    // One database connection checkout per request, opened with one round trip that audits the runtime
    // role, sets the tenant and reads the request gates (SessionSecurityService.OpenRequestConnection).
    // The hosted database is about 100 ms away, so every round trip shows up in screen load times.
    // Second factor and the 15-day session cap come before every other gate. Only the
    // security endpoints, which perform the second factor, are reachable without it.
    var db = context.RequestServices.GetRequiredService<BudgeeDbContext>();
    var gated = !context.Request.Path.StartsWithSegments("/api/v1/security");
    var security = context.RequestServices.GetRequiredService<SessionSecurityService>();
    var admission = await security.OpenRequestConnection(gated, context.RequestAborted);
    try
    {
        // Staging and production share one database: each API serves only its own environment's accounts.
        Rules.Require(!security.WrongEnvironment, "WRONG_ENVIRONMENT", security.AccountIsStaging == true
            ? "This is a test (staging) account. Sign in on the staging site instead."
            : "This account belongs to the live Budgee app. Sign in at budgeeapp.techcoeur.com instead.", 403);
        if (admission is not null)
        {
            Rules.Require(admission.Gate != SessionGate.Expired, "SESSION_EXPIRED", SessionSecurityService.ExpiredMessage, 401);
            Rules.Require(admission.Gate != SessionGate.MfaRequired, "MFA_REQUIRED", "Enter the code we emailed you to continue.", 403);
            Rules.Require(admission.Gate == SessionGate.Allowed, "PIN_REQUIRED", "Enter your PIN to continue.", 423);
            if (!context.Request.Path.StartsWithSegments("/api/v1/privacy") &&
                !context.Request.Path.StartsWithSegments("/api/v1/me/deletion"))
            {
                Rules.Require(admission.DeletionPhase is null,
                    "ACCOUNT_DELETION_PENDING", "This account is being deleted.", 409);
                if (!context.Request.Path.Equals("/api/v1/me/export", StringComparison.OrdinalIgnoreCase) &&
                    !builder.Environment.IsEnvironment("Testing"))
                    Rules.Require(admission.NoticeVersion == AccountPrivacyService.NoticeVersion,
                        "PRIVACY_NOTICE_REQUIRED", "Review and accept the privacy notice to continue.", 428);
            }
        }
        await next(context);
    }
    finally { await db.Database.GetDbConnection().CloseAsync(); }
});
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapGet("/health/ready", async (BudgeeDbContext db, HttpContext context, CancellationToken ct) =>
{
    try { await db.Set<Budgee.Domain.Identity.Wallet>().AnyAsync(ct); return Results.Ok(new { status = "ready" }); }
    catch (Exception e) when (e is not OperationCanceledException)
    {
        // Keep database messages and connection details out of logs; SQLSTATE is a safe diagnostic code.
        var postgresError = FindPostgresException(e);
        app.Logger.LogWarning(
            "Readiness database check failed: {ExceptionType}, inner {InnerExceptionType}, PostgreSQL SQLSTATE {SqlState}, request {RequestId}",
            e.GetType().Name,
            e.InnerException?.GetType().Name ?? "none",
            postgresError?.SqlState ?? "n/a",
            context.TraceIdentifier);
        return Results.StatusCode(503);
    }
}).AllowAnonymous();
app.MapBudget();
app.Run();

// The innermost Budgee method on the stack, e.g. "BudgetService.BuildForecastInput". Never includes values.
static string FailureSite(Exception exception)
{
    var chain = new List<Exception>();
    for (var current = exception; current is not null; current = current.InnerException) chain.Insert(0, current);
    foreach (var frame in chain.SelectMany(e => new System.Diagnostics.StackTrace(e, false).GetFrames()))
    {
        var method = frame.GetMethod();
        var type = method?.DeclaringType;
        // Async methods and lambdas run in compiler-generated types such as "<Mutate>d__5".
        var name = method?.Name ?? "";
        while (type?.DeclaringType is not null && type.Name.StartsWith('<')) { name = type.Name; type = type.DeclaringType; }
        if (type?.Namespace?.StartsWith("Budgee", StringComparison.Ordinal) == true)
        {
            if (name.StartsWith('<') && name.IndexOf('>') > 1) name = name[1..name.IndexOf('>')];
            return type.Name + "." + name;
        }
    }
    return "unknown";
}
static Npgsql.PostgresException? FindPostgresException(Exception exception)
{
    for (Exception? current = exception; current is not null; current = current.InnerException)
        if (current is Npgsql.PostgresException postgresException) return postgresException;
    return null;
}

// Keep two database connections open between requests (unless the connection string sets its own
// values). Opening a fresh TLS connection to the hosted database costs 3 to 4 round trips (~0.4 s),
// which every request paid after 5 minutes of no use. A keepalive every 60 s stops idle connections
// from being dropped silently by the network or the pooler.
static string WarmPool(string connection)
{
    var settings = new Npgsql.NpgsqlConnectionStringBuilder(connection);
    if (settings.MinPoolSize == 0) settings.MinPoolSize = 2;
    if (settings.KeepAlive == 0) settings.KeepAlive = 60;
    return settings.ConnectionString;
}

public partial class Program { }

public sealed class SupabaseSettings { public string Url { get; set; } = ""; }
public sealed class DatabaseSettings { public string Budgee { get; set; } = ""; }
