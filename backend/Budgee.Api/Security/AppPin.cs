using System.Security.Cryptography;
using System.Text;
using Budgee.Domain.Shared;

namespace Budgee.Api.Security;

public sealed record PinInput(string? Pin);
public sealed record UnlockResult(string UnlockToken);

/// <summary>
/// Optional 6-digit app PIN. The hash lives on the server so a copied device cannot guess it
/// offline, and wrong guesses are counted per user. Opening the app needs an unlock token that the
/// app keeps in memory only; the API checks it on every money request (header X-Budgee-Unlock).
/// </summary>
public sealed partial class SessionSecurityService
{
    public const string UnlockHeader = "X-Budgee-Unlock";
    public const int PinAttempts = 5;
    private const int PinIterations = 100_000;
    public const string PinLockedMessage = "Too many wrong PINs. Sign in again with your password and email code.";

    private bool Unlocked(SessionRow row)
    {
        var header = http.HttpContext?.Request.Headers[UnlockHeader].ToString();
        if (row.UnlockHash is null || string.IsNullOrEmpty(header) || header.Length > 100) return false;
        return CryptographicOperations.FixedTimeEquals(row.UnlockHash, SHA256.HashData(Encoding.UTF8.GetBytes(header)));
    }

    // Replaces this session's unlock token. The previous token (another tab, an old app run) stops working.
    private async Task<string> Unlock(CancellationToken ct)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        await Execute("""
            UPDATE budgee.auth_sessions SET "UnlockHash" = @hash WHERE "SessionId" = @session AND "UserId" = @user
            """, ct, ("hash", SHA256.HashData(Encoding.UTF8.GetBytes(token))), ("session", SessionId), ("user", user.Id));
        return token;
    }

    private async Task<SessionRow> Verified(CancellationToken ct)
    {
        var row = await Session(ct);
        var gate = Classify(row);
        ThrowIfExpired(gate);
        Rules.Require(gate != SessionGate.MfaRequired, "MFA_REQUIRED", "Enter the code we emailed you to continue.", 403);
        return row!;
    }

    public async Task<UnlockResult> SetPin(string? pin, CancellationToken ct)
    {
        RequireMfaEnabled();
        var row = await Verified(ct);
        // Changing or adding a PIN needs an unlocked app: the current PIN, or a fresh email code.
        Rules.Require(!row.PinSet || Unlocked(row), "PIN_REQUIRED", "Enter your current PIN first.", 423);
        Rules.Require(ValidPin(pin), "PIN_WEAK", "Use 6 digits that are not all the same or in a row, like 123456.");
        var salt = RandomNumberGenerator.GetBytes(16);
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await Execute("""
            INSERT INTO budgee.user_security ("UserId", "PinSalt", "PinHash", "PinFailedAttempts", "PinPromptedAt", "PinUpdatedAt")
            VALUES (@user, @salt, @hash, 0, @now, @now)
            ON CONFLICT ("UserId") DO UPDATE SET "PinSalt" = EXCLUDED."PinSalt", "PinHash" = EXCLUDED."PinHash",
                "PinFailedAttempts" = 0, "PinPromptedAt" = coalesce(budgee.user_security."PinPromptedAt", EXCLUDED."PinPromptedAt"),
                "PinUpdatedAt" = EXCLUDED."PinUpdatedAt"
            """, ct, ("user", user.Id), ("salt", salt), ("hash", PinHash(pin!, salt)), ("now", now));
        var token = await Unlock(ct);
        await transaction.CommitAsync(ct);
        return new(token);
    }

    public async Task RemovePin(CancellationToken ct)
    {
        RequireMfaEnabled();
        var row = await Verified(ct);
        Rules.Require(!row.PinSet || Unlocked(row), "PIN_REQUIRED", "Enter your current PIN first.", 423);
        await Execute("""
            UPDATE budgee.user_security SET "PinSalt" = NULL, "PinHash" = NULL, "PinFailedAttempts" = 0, "PinUpdatedAt" = @now
            WHERE "UserId" = @user
            """, ct, ("now", clock.GetUtcNow()), ("user", user.Id));
    }

    // "Not now" on the first-setup prompt. The PIN can still be added later from More.
    public async Task SkipPin(CancellationToken ct)
    {
        RequireMfaEnabled();
        await Verified(ct);
        await Execute("""
            INSERT INTO budgee.user_security ("UserId", "PinPromptedAt") VALUES (@user, @now)
            ON CONFLICT ("UserId") DO UPDATE SET "PinPromptedAt" = coalesce(budgee.user_security."PinPromptedAt", EXCLUDED."PinPromptedAt")
            """, ct, ("user", user.Id), ("now", clock.GetUtcNow()));
    }

    public async Task<UnlockResult> VerifyPin(string? pin, CancellationToken ct)
    {
        RequireMfaEnabled();
        var row = await Verified(ct);
        Rules.Require(row.PinSet, "PIN_NOT_SET", "This account has no PIN.", 409);
        Rules.Require(pin is { Length: 6 } && pin.All(char.IsAsciiDigit), "PIN_FORMAT", "Enter your 6-digit PIN.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await Execute("SELECT pg_advisory_xact_lock(hashtextextended('budgee:pin:' || @user, 0))", ct, ("user", user.Id.ToString()));
        byte[] salt, hash; int failures;
        await using (var command = Command("""
            SELECT "PinSalt", "PinHash", "PinFailedAttempts" FROM budgee.user_security WHERE "UserId" = @user AND "PinHash" IS NOT NULL
            """, ("user", user.Id)))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            Rules.Require(await reader.ReadAsync(ct), "PIN_NOT_SET", "This account has no PIN.", 409);
            (salt, hash, failures) = (reader.GetFieldValue<byte[]>(0), reader.GetFieldValue<byte[]>(1), reader.GetInt32(2));
        }
        if (CryptographicOperations.FixedTimeEquals(hash, PinHash(pin!, salt)))
        {
            await Execute("""UPDATE budgee.user_security SET "PinFailedAttempts" = 0 WHERE "UserId" = @user""", ct, ("user", user.Id));
            var token = await Unlock(ct);
            await transaction.CommitAsync(ct);
            return new(token);
        }
        failures++;
        if (failures >= PinAttempts)
        {
            // Every signed-in device for this user must sign in again with password and email code.
            await Execute("""UPDATE budgee.user_security SET "PinFailedAttempts" = 0 WHERE "UserId" = @user""", ct, ("user", user.Id));
            await RevokeAll(ct);
            await transaction.CommitAsync(ct);
            throw new RuleViolation("SESSION_EXPIRED", PinLockedMessage, 401);
        }
        await Execute("""UPDATE budgee.user_security SET "PinFailedAttempts" = @failures WHERE "UserId" = @user""", ct,
            ("failures", failures), ("user", user.Id));
        await transaction.CommitAsync(ct);
        var left = PinAttempts - failures;
        throw new RuleViolation("PIN_INVALID", left == 1 ? "Wrong PIN. 1 try left before you must sign in again." : $"Wrong PIN. {left} tries left.", 400);
    }

    // Forgot PIN: end every sign-in and clear the PIN. After signing in again with password and
    // email code, the user is offered a new PIN. Clearing it alone would unlock other devices.
    public async Task ForgotPin(CancellationToken ct)
    {
        RequireMfaEnabled();
        await Verified(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await RevokeAll(ct);
        await Execute("""
            UPDATE budgee.user_security SET "PinSalt" = NULL, "PinHash" = NULL, "PinFailedAttempts" = 0,
                "PinPromptedAt" = NULL, "PinUpdatedAt" = @now WHERE "UserId" = @user
            """, ct, ("now", clock.GetUtcNow()), ("user", user.Id));
        await transaction.CommitAsync(ct);
    }

    private Task RevokeAll(CancellationToken ct) => Execute("""
        UPDATE budgee.auth_sessions SET "RevokedAt" = @now, "UnlockHash" = NULL WHERE "UserId" = @user AND "RevokedAt" IS NULL
        """, ct, ("now", clock.GetUtcNow()), ("user", user.Id));

    private void RequireMfaEnabled() =>
        Rules.Require(settings.Value.MfaRequired, "PIN_UNAVAILABLE", "PIN needs sign-in codes to be turned on.", 409);

    public static bool ValidPin(string? pin)
    {
        if (pin is not { Length: 6 } || !pin.All(char.IsAsciiDigit)) return false;
        if (pin.Distinct().Count() == 1) return false;
        var up = true; var down = true;
        for (var i = 1; i < pin.Length; i++)
        {
            up &= pin[i] - pin[i - 1] == 1;
            down &= pin[i - 1] - pin[i] == 1;
        }
        return !up && !down;
    }

    private static byte[] PinHash(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, PinIterations, HashAlgorithmName.SHA256, 32);
}
