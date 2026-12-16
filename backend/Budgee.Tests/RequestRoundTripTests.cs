using System.Diagnostics;
using System.Net.Http.Json;
using Npgsql;
namespace Budgee.Tests;

// The hosted database is about 100 ms away from the API, so every database round trip shows up in
// how long a screen takes to load. A request checks out one connection, audits the role, sets the
// tenant and reads its gates in ONE round trip, and Home and By payday read their records in one more.
public sealed class RequestRoundTripTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private const string Audit = "SELECT current_user = 'budgee_api'";

    [Fact]
    public async Task EachRequestAuditsOneConnectionAndChecksItsGatesInOneQuery()
    {
        var port = new NpgsqlConnectionStringBuilder(fixture.RuntimeConnectionString).Port;
        var statements = new List<string>();
        var trips = 0;
        var recording = false;
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name.StartsWith("Npgsql", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                // Other test classes run in parallel against their own databases; keep only ours.
                var server = a.GetTagItem("server.port") ?? a.GetTagItem("net.peer.port");
                var text = a.GetTagItem("db.query.text") as string ?? a.GetTagItem("db.statement") as string;
                if (recording && Convert.ToInt32(server, System.Globalization.CultureInfo.InvariantCulture) == port)
                    lock (statements) { trips++; if (text is not null) statements.Add(text); }
            }
        };
        ActivitySource.AddActivityListener(listener);
        using var c = fixture.Client(Guid.NewGuid());
        using var open = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me")
        { Content = JsonContent.Create(new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 }) };
        open.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await c.SendAsync(open)).EnsureSuccessStatusCode();

        foreach (var (path, most) in new[] { ("/me", 2), ("/plans/current", 2), ("/plans/paydays", 2) })
        {
            lock (statements) { statements.Clear(); trips = 0; }
            recording = true;
            (await c.GetAsync("/api/v1" + path)).EnsureSuccessStatusCode();
            recording = false;
            lock (statements)
            {
                var all = string.Join("\n", statements);
                Assert.Equal(1, CountOf(all, Audit));
                Assert.Equal(1, CountOf(all, "set_config('budgee.user_id'"));
                // Once in the gate query and once in the account environment stamp (same round trip).
                Assert.Equal(2, CountOf(all, "budgee.deletion_phase()"));
                Assert.Equal(2, CountOf(all, "budgee.account_environments")); // stamp and read, one statement
                Assert.True(trips <= most, $"{path}: {trips} database round trips:\n{all}");
            }
        }
    }

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }
}
