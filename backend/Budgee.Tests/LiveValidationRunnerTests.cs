using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace Budgee.Tests;

public sealed class LiveValidationRunnerTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task OperatorRunnerExercisesRealApiAndRestrictedSqlWhileReusingExistingTestWallets()
    {
        fixture.UseKestrel(0);
        var users = new[] { Guid.NewGuid(), Guid.NewGuid() };
        using var a = fixture.Client(users[0]); using var b = fixture.Client(users[1]);
        async Task Seed(HttpClient client, long amount)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me")
            {
                Content = JsonContent.Create(new { availableMinor = amount, bufferMinor = 0, plannedSavingsMinor = 0 })
            };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            (await client.SendAsync(request)).EnsureSuccessStatusCode();
        }
        await Seed(a, 12345); await Seed(b, 3210);
        var root = Path.GetFullPath("../../../../../", AppContext.BaseDirectory);
        var directory = Path.Combine(Path.GetTempPath(), "bg11-runner-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var start = new ProcessStartInfo("python3") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("""
                import importlib.util, json, sys
                from pathlib import Path
                data = json.loads(sys.stdin.read())
                spec = importlib.util.spec_from_file_location('bg11', data['script'])
                bg11 = importlib.util.module_from_spec(spec); spec.loader.exec_module(bg11)
                db = bg11.Database('test-only-password'); db.connection = data['database']
                validation = bg11.Validation(data['origin'].rstrip('/'), db, Path(data['report']), 'disposable-integration-test')
                sessions = data['sessions']
                snapshots = [validation.setup_wallet(session) for session in sessions]
                validation.authentication(sessions)
                fixtures = [validation.create_fixture(session, alias) for session, alias in zip(sessions, ('A','B'))]
                validation.isolation(sessions, fixtures)
                for session, fixture, original in zip(sessions, fixtures, snapshots):
                    validation.payment_checks(session, fixture, original['/me']['availableMinor'])
                validation.passed('concurrent_payment_receipt_audit_counts_and_mismatched_keys', {'tenants_checked':2})
                validation.preserve_existing(sessions, snapshots)
                validation.sql_checks(sessions, fixtures)
                # No further auth reads follow the quota test; avoid waiting a minute for its reset.
                bg11.time.sleep = lambda seconds: None
                validation.rate_limit(sessions)
                validation.save()
                """);
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new
            {
                script = Path.Combine(root, "scripts/validate-bg11.py"), database = fixture.RuntimePsqlConnection,
                origin = a.BaseAddress!.ToString(), report = Path.Combine(directory, "report.json"),
                sessions = new[] { new { user = users[0], token = a.DefaultRequestHeaders.Authorization!.Parameter, algorithm = "RS256" }, new { user = users[1], token = b.DefaultRequestHeaders.Authorization!.Parameter, algorithm = "RS256" } }
            }));
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch { process.Kill(entireProcessTree: true); throw; }
            Assert.True(process.ExitCode == 0, await stdout + "\n" + await stderr);
            var report = JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(Path.Combine(directory, "report.json")));
            var checks = report.GetProperty("checks");
            foreach (var check in checks.EnumerateObject()) Assert.Equal("PASS", check.Value.GetProperty("result").GetString());
            Assert.Equal("PASS", checks.GetProperty("existing_wallets_and_financial_records_preserved").GetProperty("result").GetString());
            Assert.Equal("PASS", checks.GetProperty("live_rate_limit_and_rejected_write_preservation").GetProperty("result").GetString());
            // Financial success alone must never be represented as completed live key/expiry validation.
            Assert.Equal("INCOMPLETE", report.GetProperty("result").GetString());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
