using Budgee.Api.Emails;
using System.Data.Common;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Budgee.Application.Shared;
using Budgee.Domain.Shared;
using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Budgee.Api.Security;

public sealed class SecuritySettings
{
    // Off only in test hosts that exercise other features; production always requires it.
    public bool MfaRequired { get; set; } = true;
}

public sealed class SmtpSettings
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
    public string FromName { get; set; } = "Budgee";
    public bool Complete => !string.IsNullOrWhiteSpace(Host) && Port is > 0 and < 65536 &&
        !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password) &&
        MailAddress.TryCreate(From, out _);
}

/// <summary>Delivers a one-time login code. Email is the first factor; others can implement their own sender.</summary>
public interface ILoginCodeSender
{
    Task Send(string email, string code, TimeSpan validFor, CancellationToken ct);
}

public sealed class SmtpLoginCodeSender(IOptions<SmtpSettings> options, TimeProvider clock) : ILoginCodeSender
{
    public async Task Send(string email, string code, TimeSpan validFor, CancellationToken ct)
    {
        var settings = options.Value;
        using var message = new MailMessage(new MailAddress(settings.From, settings.FromName), new MailAddress(email));
        EmailTransportContent.Attach(message, LoginCodeEmail.Render(code, validFor, clock.GetUtcNow().Year));
        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = true, // STARTTLS on 587
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(settings.Username, settings.Password),
            Timeout = 10000 // fail fast when the host blocks outbound SMTP
        };
        await client.SendMailAsync(message, ct);
    }
}

/// <summary>
/// Which environment this API serves. Staging and production share one database for now, so each
/// account is stamped by the first API that serves it (budgee.account_environments) and, with
/// SeparateAccounts on, only that environment's API serves it afterwards.
/// </summary>
public sealed class DeploymentSettings
{
    public bool IsStaging { get; set; }
    public bool SeparateAccounts { get; set; } = true;
}

public enum SessionGate { Allowed, MfaRequired, Expired, PinRequired }

/// <summary>The result of <see cref="SessionSecurityService.OpenRequestConnection"/>: session gate, deletion phase and accepted notice.</summary>
public sealed record Admission(SessionGate Gate, string? DeletionPhase, string? NoticeVersion);

public sealed record PinStatus(bool Set, bool Unlocked, bool PromptPending);
public sealed record SecurityStatus(bool MfaRequired, bool Verified, DateTimeOffset? ExpiresAt, string[] Factors, string? Email, PinStatus Pin);
public sealed record CodeSent(string SentTo, int ExpiresInSeconds, int ResendAfterSeconds);
public sealed record CodeVerified(DateTimeOffset ExpiresAt, string UnlockToken);
public sealed record VerifyLoginCode(string Code);

/// <summary>
/// Second-factor checks for Supabase sessions. One auth_sessions row per provider session
/// (the JWT session_id) that passed MFA. A row lasts SessionLifetime from verification;
/// token refreshes never extend it, so the user signs in again with MFA after 15 days.
/// </summary>
public sealed partial class SessionSecurityService(
    BudgeeDbContext db, IHttpContextAccessor http, ICurrentUser user, ILoginCodeSender sender,
    IOptions<SecuritySettings> settings, TimeProvider clock, ILogger<SessionSecurityService> logger,
    IOptions<DeploymentSettings> deployment)
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(15);
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ResendWait = TimeSpan.FromSeconds(60);
    public const int CodesPerHour = 5;
    public const int AttemptsPerCode = 5;
    public const string EmailFactor = "email";

    private Guid SessionId => Guid.TryParse(http.HttpContext?.User.FindFirst("session_id")?.Value, out var id) ? id : Guid.Empty;
    private string? Email => http.HttpContext?.User.FindFirst("email")?.Value is { Length: > 0 } email && MailAddress.TryCreate(email, out _) ? email : null;

    /// <summary>Whether the signed-in account is a staging account; set by <see cref="OpenRequestConnection"/>.</summary>
    public bool? AccountIsStaging { get; private set; }

    /// <summary>True when this API must refuse the signed-in account because it belongs to the other environment.</summary>
    public bool WrongEnvironment => deployment.Value.SeparateAccounts && AccountIsStaging is { } staging && staging != deployment.Value.IsStaging;

    public async Task<SessionGate> Gate(CancellationToken ct) => Classify(settings.Value.MfaRequired ? await Session(ct) : null);

    /// <summary>
    /// Opens this request's one database connection and, in a single round trip, runs the runtime role
    /// audit, sets the tenant and (when <paramref name="admit"/>) reads every gate that guards a financial
    /// request: second factor, 15-day cap, PIN, account deletion and privacy consent. It always stamps and
    /// reads the account's environment (staging or production), see <see cref="DeploymentSettings"/>. The hosted database
    /// is about 100 ms away, so these used to cost three to five round trips per request.
    /// The connection is opened directly, so EF Core's connection interceptors do not repeat the audit and
    /// tenant setting, and EF Core leaves it open for the whole request. The caller closes it.
    /// A failed audit raises inside the batch, so the tenant setting and gate query never run.
    /// </summary>
    public async Task<Admission?> OpenRequestConnection(bool admit, CancellationToken ct)
    {
        var connection = (Npgsql.NpgsqlConnection)db.Database.GetDbConnection();
        await connection.OpenAsync(ct);
        try
        {
            await using var batch = connection.CreateBatch();
            batch.BatchCommands.Add(new(RuntimeSecurityInterceptor.AbortingAuditSql));
            var tenant = new Npgsql.NpgsqlBatchCommand("SELECT set_config('budgee.user_id', @tenant, false)");
            tenant.Parameters.AddWithValue("tenant", user.Id.ToString());
            batch.BatchCommands.Add(tenant);
            // Stamps a new account with this API's environment, then reads the account's stamp.
            // The CTE's SELECT cannot see its own INSERT, so at most one branch returns a row.
            // A deleted (or deleting) account is never stamped again.
            var environment = new Npgsql.NpgsqlBatchCommand("""
                WITH stamped AS (
                    INSERT INTO budgee.account_environments ("UserId", "IsStaging")
                    SELECT @user, @staging WHERE budgee.deletion_phase() IS NULL
                    ON CONFLICT ("UserId") DO NOTHING RETURNING "IsStaging")
                SELECT "IsStaging" FROM stamped
                UNION ALL SELECT "IsStaging" FROM budgee.account_environments WHERE "UserId" = @user
                """);
            environment.Parameters.AddWithValue("user", user.Id);
            environment.Parameters.AddWithValue("staging", deployment.Value.IsStaging);
            batch.BatchCommands.Add(environment);
            if (admit)
            {
                var gates = new Npgsql.NpgsqlBatchCommand("""
                    SELECT s."ExpiresAt", s."RevokedAt", s."UnlockHash", u."PinHash" IS NOT NULL, u."PinPromptedAt" IS NOT NULL,
                        budgee.deletion_phase(),
                        (SELECT c."NoticeVersion" FROM budgee.privacy_consents c WHERE c."UserId" = @user)
                    FROM (SELECT 1) AS one
                    LEFT JOIN budgee.auth_sessions s ON s."SessionId" = @session AND s."UserId" = @user
                    LEFT JOIN budgee.user_security u ON u."UserId" = s."UserId"
                    """);
                gates.Parameters.AddWithValue("session", SessionId);
                gates.Parameters.AddWithValue("user", user.Id);
                batch.BatchCommands.Add(gates);
            }
            await using var reader = await batch.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            RuntimeSecurityInterceptor.EnsureSafe(reader.GetValue(0));
            await reader.NextResultAsync(ct);
            await reader.NextResultAsync(ct);
            AccountIsStaging = await reader.ReadAsync(ct) ? reader.GetBoolean(0) : null;
            if (!admit) return null;
            await reader.NextResultAsync(ct);
            await reader.ReadAsync(ct);
            SessionRow? row = SessionId == Guid.Empty || reader.IsDBNull(0) ? null : new(reader.GetFieldValue<DateTimeOffset>(0),
                reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
                reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2), reader.GetBoolean(3), reader.GetBoolean(4));
            var phase = reader.IsDBNull(5) ? null : reader.GetString(5);
            var notice = reader.IsDBNull(6) ? null : reader.GetString(6);
            return new(Classify(settings.Value.MfaRequired ? row : null), string.IsNullOrEmpty(phase) ? null : phase, notice);
        }
        catch
        {
            await connection.CloseAsync();
            throw;
        }
    }

    private SessionGate Classify(SessionRow? row)
    {
        if (!settings.Value.MfaRequired) return SessionGate.Allowed;
        if (row is null) return SessionGate.MfaRequired;
        if (row.RevokedAt is not null || row.ExpiresAt <= clock.GetUtcNow()) return SessionGate.Expired;
        return row.PinSet && !Unlocked(row) ? SessionGate.PinRequired : SessionGate.Allowed;
    }

    public async Task<SecurityStatus> Status(CancellationToken ct)
    {
        var row = settings.Value.MfaRequired ? await Session(ct) : null;
        var gate = Classify(row);
        ThrowIfExpired(gate);
        var verified = gate is SessionGate.Allowed or SessionGate.PinRequired;
        var pin = new PinStatus(row?.PinSet ?? false, gate == SessionGate.Allowed, verified && row is { PinSet: false, PinPrompted: false });
        return new(settings.Value.MfaRequired, verified, row?.ExpiresAt, [EmailFactor], Email is { } email ? Mask(email) : null, pin);
    }

    public async Task<CodeSent> SendEmailCode(CancellationToken ct)
    {
        var gate = await Gate(ct);
        ThrowIfExpired(gate);
        Rules.Require(gate == SessionGate.MfaRequired, "MFA_ALREADY_VERIFIED", "This sign-in is already verified.", 409);
        var email = Email;
        Rules.Require(email is not null, "MFA_EMAIL_MISSING", "This account has no email address for sign-in codes.", 409);
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        var id = Guid.NewGuid();
        var salt = RandomNumberGenerator.GetBytes(16);
        var now = clock.GetUtcNow();
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await Lock(ct);
            var (last, recent) = await Throttle(now, ct);
            if (last is { } previous && now - previous < ResendWait)
            {
                var wait = (int)Math.Ceiling((ResendWait - (now - previous)).TotalSeconds);
                http.HttpContext!.Response.Headers.RetryAfter = wait.ToString(System.Globalization.CultureInfo.InvariantCulture);
                throw new RuleViolation("CODE_RESEND_WAIT", $"Wait {wait} seconds before asking for another code.", 429);
            }
            if (recent >= CodesPerHour)
            {
                http.HttpContext!.Response.Headers.RetryAfter = "3600";
                throw new RuleViolation("CODE_LIMIT", "Too many codes were requested. Try again in an hour.", 429);
            }
            await Execute("""
                UPDATE budgee.mfa_challenges SET "ClosedAt" = @now
                WHERE "UserId" = @user AND "SessionId" = @session AND "ClosedAt" IS NULL
                """, ct, ("now", now), ("user", user.Id), ("session", SessionId));
            await Execute("""
                INSERT INTO budgee.mfa_challenges ("Id", "UserId", "SessionId", "Factor", "Salt", "CodeHash", "CreatedAt", "ExpiresAt")
                VALUES (@id, @user, @session, 'email', @salt, @hash, @now, @expires)
                """, ct, ("id", id), ("user", user.Id), ("session", SessionId), ("salt", salt),
                ("hash", Hash(id, salt, code)), ("now", now), ("expires", now + CodeLifetime));
            await transaction.CommitAsync(ct);
        }
        try
        {
            await sender.Send(email!, code, CodeLifetime, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never log the address, code or provider response.
            // Safe diagnostics only: SMTP status and exception types, never the message text.
            logger.LogError("Login code delivery failed: {ExceptionType}, status {SmtpStatus}, inner {InnerExceptionType}, socket error {SocketError}",
                e.GetType().Name, (e as SmtpException)?.StatusCode.ToString() ?? (e is GmailApiException g ? $"{g.Step} HTTP {g.Status}" : "n/a"), e.InnerException?.GetType().Name ?? "none",
                FindSocketError(e) ?? "n/a");
            await Execute("""UPDATE budgee.mfa_challenges SET "ClosedAt" = @now WHERE "Id" = @id""", ct, ("now", clock.GetUtcNow()), ("id", id));
            throw new RuleViolation("CODE_SEND_FAILED", "Could not send the code right now. Try again in a minute.", 503);
        }
        return new(Mask(email!), (int)CodeLifetime.TotalSeconds, (int)ResendWait.TotalSeconds);
    }

    public async Task<CodeVerified> VerifyEmailCode(string? code, CancellationToken ct)
    {
        code = code?.Trim();
        Rules.Require(code is { Length: 6 } && code.All(char.IsAsciiDigit), "CODE_FORMAT", "Enter the 6-digit code from the email.");
        var gate = await Gate(ct);
        ThrowIfExpired(gate);
        Rules.Require(gate == SessionGate.MfaRequired, "MFA_ALREADY_VERIFIED", "This sign-in is already verified.", 409);
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await Lock(ct);
        Guid id; byte[] salt, hash; DateTimeOffset expires; int attempts;
        await using (var command = Command("""
            SELECT "Id", "Salt", "CodeHash", "ExpiresAt", "Attempts" FROM budgee.mfa_challenges
            WHERE "UserId" = @user AND "SessionId" = @session AND "ClosedAt" IS NULL
            ORDER BY "CreatedAt" DESC LIMIT 1
            """, ("user", user.Id), ("session", SessionId)))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct))
                throw new RuleViolation("CODE_EXPIRED", "This code has expired. Ask for a new one.", 400);
            (id, salt, hash, expires, attempts) = (reader.GetGuid(0), reader.GetFieldValue<byte[]>(1), reader.GetFieldValue<byte[]>(2),
                reader.GetFieldValue<DateTimeOffset>(3), reader.GetInt32(4));
        }
        if (expires <= now)
        {
            await Close(id, now, ct);
            await transaction.CommitAsync(ct);
            throw new RuleViolation("CODE_EXPIRED", "This code has expired. Ask for a new one.", 400);
        }
        if (!CryptographicOperations.FixedTimeEquals(hash, Hash(id, salt, code!)))
        {
            attempts++;
            await Execute("""
                UPDATE budgee.mfa_challenges SET "Attempts" = @attempts, "ClosedAt" = CASE WHEN @attempts >= @max THEN @now END
                WHERE "Id" = @id
                """, ct, ("attempts", attempts), ("max", AttemptsPerCode), ("now", now), ("id", id));
            await transaction.CommitAsync(ct);
            var left = AttemptsPerCode - attempts;
            throw left <= 0
                ? new RuleViolation("CODE_EXPIRED", "Too many wrong codes. Ask for a new one.", 400)
                : new RuleViolation("CODE_INVALID", left == 1 ? "That code is not right. 1 try left." : $"That code is not right. {left} tries left.", 400);
        }
        await Close(id, now, ct);
        await Execute("""
            INSERT INTO budgee.auth_sessions ("SessionId", "UserId", "Factor", "VerifiedAt", "ExpiresAt")
            VALUES (@session, @user, 'email', @now, @expires) ON CONFLICT ("SessionId") DO NOTHING
            """, ct, ("session", SessionId), ("user", user.Id), ("now", now), ("expires", now + SessionLifetime));
        var row = await Session(ct);
        Rules.Require(row is { RevokedAt: null } && row.ExpiresAt > now, "SESSION_EXPIRED", ExpiredMessage, 401);
        // A fresh second factor also unlocks this app session, so no PIN is asked right after sign-in.
        var token = await Unlock(ct);
        await transaction.CommitAsync(ct);
        return new(row!.ExpiresAt, token);
    }

    private static string? FindSocketError(Exception e)
    {
        for (Exception? current = e; current is not null; current = current.InnerException)
            if (current is System.Net.Sockets.SocketException socket) return socket.SocketErrorCode.ToString();
        return null;
    }

    public const string ExpiredMessage = "Your sign-in has ended. Sign in again with your password and email code.";

    private static void ThrowIfExpired(SessionGate gate) =>
        Rules.Require(gate != SessionGate.Expired, "SESSION_EXPIRED", ExpiredMessage, 401);

    public static string Mask(string email)
    {
        var at = email.LastIndexOf('@');
        return at <= 0 ? "your email" : email[0] + "***" + email[at..];
    }

    private static byte[] Hash(Guid id, byte[] salt, string code) =>
        HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(id.ToString("N") + ":" + code));

    private Task Close(Guid id, DateTimeOffset now, CancellationToken ct) =>
        Execute("""UPDATE budgee.mfa_challenges SET "ClosedAt" = @now WHERE "Id" = @id""", ct, ("now", now), ("id", id));

    // One code operation per user at a time, so parallel requests cannot bypass throttles or attempt limits.
    private Task Lock(CancellationToken ct) =>
        Execute("SELECT pg_advisory_xact_lock(hashtextextended('budgee:mfa:' || @user, 0))", ct, ("user", user.Id.ToString()));

    private async Task<(DateTimeOffset? Last, long Recent)> Throttle(DateTimeOffset now, CancellationToken ct)
    {
        await using var command = Command("""
            SELECT max("CreatedAt"), count(*) FILTER (WHERE "CreatedAt" > @since) FROM budgee.mfa_challenges WHERE "UserId" = @user
            """, ("since", now - TimeSpan.FromHours(1)), ("user", user.Id));
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return (reader.IsDBNull(0) ? null : reader.GetFieldValue<DateTimeOffset>(0), reader.GetInt64(1));
    }

    private sealed record SessionRow(DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt, byte[]? UnlockHash, bool PinSet, bool PinPrompted);

    private async Task<SessionRow?> Session(CancellationToken ct)
    {
        if (SessionId == Guid.Empty) return null;
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = Command("""
                SELECT s."ExpiresAt", s."RevokedAt", s."UnlockHash", u."PinHash" IS NOT NULL, u."PinPromptedAt" IS NOT NULL
                FROM budgee.auth_sessions s LEFT JOIN budgee.user_security u ON u."UserId" = s."UserId"
                WHERE s."SessionId" = @session AND s."UserId" = @user
                """, ("session", SessionId), ("user", user.Id));
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;
            return new(reader.GetFieldValue<DateTimeOffset>(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
                reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2), reader.GetBoolean(3), reader.GetBoolean(4));
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private async Task Execute(string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = Command(sql, parameters);
            await command.ExecuteNonQueryAsync(ct);
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }

    private DbCommand Command(string sql, params (string Name, object Value)[] parameters)
    {
        var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        return command;
    }
}
