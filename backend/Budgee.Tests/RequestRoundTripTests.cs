using System.Diagnostics;
using System.Net.Http.Json;
using Npgsql;
namespace Budgee.Tests;

// The hosted database is about 100 ms away from the API, so every database round trip shows up in
// how long a screen takes to load. A request must check out one connection (one role audit and one
// tenant setting), and read its second factor, deletion and consent gates in one query.
public sealed class RequestRoundTripTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private const string Audit = "SELECT current_user = 'budgee_api'";

    [Fact]
    public async Task EachRequestAuditsOneConnectionAndChecksItsGatesInOneQuery()
    {
        var port = new NpgsqlConnectionStringBuilder(fixture.RuntimeConnectionString).Port;
        var statements = new List<string>();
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
                if (recording && text is not null && Convert.ToInt32(server, System.Globalization.CultureInfo.InvariantCulture) == port)
                    lock (statements) statements.Add(text);
            }
        };
        ActivitySource.AddActivityListener(listener);
        using var c = fixture.Client(Guid.NewGuid());
        using var open = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me")
        { Content = JsonContent.Create(new { availableMinor = 100_000, bufferMinor = 0, plannedSavingsMinor = 0 }) };
        open.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        (await c.SendAsync(open)).EnsureSuccessStatusCode();

        foreach (var (path, most) in new[] { ("/me", 4), ("/plans/current", 10) })
        {
            lock (statements) statements.Clear();
            recording = true;
            (await c.GetAsync("/api/v1" + path)).EnsureSuccessStatusCode();
            recording = false;
            lock (statements)
            {
                Assert.Equal(1, statements.Count(s => s.StartsWith(Audit, StringComparison.Ordinal)));
                Assert.Equal(1, statements.Count(s => s.Contains("set_config('budgee.user_id'", StringComparison.Ordinal)));
                Assert.Equal(1, statements.Count(s => s.Contains("budgee.deletion_phase()", StringComparison.Ordinal)));
                Assert.True(statements.Count <= most, $"{path}: {statements.Count} database round trips");
            }
        }
    }
}
