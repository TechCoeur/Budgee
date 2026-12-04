using Npgsql;

namespace Budgee.Infrastructure.Persistence;

public static class DatabaseConnectionPolicy
{
    public static bool IsRuntimeConnectionSafe(string connection, bool disposableTest = false)
    {
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(connection);
            return IsTransportSafe(settings, disposableTest) &&
                (settings.Username == "budgee_api" || settings.Username?.StartsWith("budgee_api.", StringComparison.Ordinal) == true);
        }
        catch (ArgumentException) { return false; }
    }

    public static bool IsDeletionWorkerConnectionSafe(string connection, bool disposableTest = false)
    {
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(connection);
            return IsTransportSafe(settings, disposableTest) &&
                (settings.Username == "budgee_deletion_worker" ||
                 settings.Username?.StartsWith("budgee_deletion_worker.", StringComparison.Ordinal) == true);
        }
        catch (ArgumentException) { return false; }
    }

    public static void ValidateMigrationConnection(string connection)
    {
        try
        {
            if (IsTransportSafe(new NpgsqlConnectionStringBuilder(connection), false)) return;
        }
        catch (ArgumentException) { }
        // Never include the supplied value: it may contain an owner password.
        throw new InvalidOperationException("Migration connection requires a direct/session endpoint, verified TLS outside loopback, and reset-on-close pooling.");
    }

    private static bool IsTransportSafe(NpgsqlConnectionStringBuilder settings, bool disposableTest)
    {
        var loopback = settings.Host is "localhost" or "127.0.0.1" or "::1";
        return !string.IsNullOrWhiteSpace(settings.Host) && settings.Port != 6543 &&
            !settings.NoResetOnClose && !settings.Multiplexing &&
            (settings.SslMode == SslMode.VerifyFull || loopback || disposableTest);
    }
}
