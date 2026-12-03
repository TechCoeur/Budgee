using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
namespace Budgee.Tests;

public sealed class ApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task ExportIncludesOwnedFinancialRecordsAndExcludesOtherTenant()
    {
        using var owner = fixture.Client(Guid.NewGuid());
        using var other = fixture.Client(Guid.NewGuid());
        await Setup(owner, 10000);
        await Setup(other, 90000);
        (await Write(owner, "/expenses", new { name = "Owner's rent", amountMinor = 3000,
            firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        (await Write(other, "/expenses", new { name = "Other tenant private debt", amountMinor = 7000,
            firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();

        using var response = await owner.GetAsync("/api/v1/me/export");
        response.EnsureSuccessStatusCode();
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var raw = await response.Content.ReadAsStringAsync();
        Assert.Contains("Owner's rent", raw);
        Assert.DoesNotContain("Other tenant private debt", raw);
        var export = JsonDocument.Parse(raw).RootElement;
        Assert.Equal(1, export.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(10000, export.GetProperty("wallets")[0].GetProperty("availableMinor").GetInt64());
        Assert.Single(export.GetProperty("obligations").EnumerateArray());
        Assert.NotEmpty(export.GetProperty("auditEvents").EnumerateArray());
    }
    [Fact]
    public async Task GoalContributionRetryConsumesPlannedProtectionOnce()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Setup(client, 10000);
        var goal = await Json(await Write(client, "/savings-goals", new {
            name = "Emergency fund", targetMinor = 5000, plannedMinor = 300
        }));
        var id = goal.GetProperty("id").GetGuid();
        Assert.Equal(9700, (await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"))
            .GetProperty("safeToSpendMinor").GetInt64());
        (await Write(client, $"/savings-goals/{id}/contributions", new { amountMinor = 1000 })).EnsureSuccessStatusCode();
        var key = Guid.NewGuid();
        var first = await Json(await Write(client, $"/savings-goals/{id}/contributions", new { amountMinor = 500 }, key));
        var retry = await Json(await Write(client, $"/savings-goals/{id}/contributions", new { amountMinor = 500 }, key));
        Assert.Equal(first.GetProperty("savedMinor").GetInt64(), retry.GetProperty("savedMinor").GetInt64());
        Assert.Equal(1500, first.GetProperty("savedMinor").GetInt64());
        Assert.Equal(0, first.GetProperty("plannedMinor").GetInt64());
        Assert.Equal(8500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me"))
            .GetProperty("availableMinor").GetInt64());
        var ledger = await client.GetFromJsonAsync<JsonElement>($"/api/v1/savings-goals/{id}/contributions");
        Assert.Equal(2, ledger.GetArrayLength());
        Assert.Equal(300, ledger[0].GetProperty("plannedConsumedMinor").GetInt64());
        Assert.Equal(8500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"))
            .GetProperty("safeToSpendMinor").GetInt64());
    }
    [Fact]
    public async Task SuspendingGoalReleasesProtectionButKeepsProgressAndHistory()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        var goal = await Json(await Write(client, "/savings-goals", new {
            name = "Trip", targetMinor = 5000, plannedMinor = 300
        }));
        var id = goal.GetProperty("id").GetGuid();
        (await Write(client, $"/savings-goals/{id}/contributions", new { amountMinor = 100 })).EnsureSuccessStatusCode();
        var preview = await client.GetFromJsonAsync<JsonElement>($"/api/v1/savings-goals/{id}/suspend-preview");
        Assert.Equal(200, preview.GetProperty("releasedProtectionMinor").GetInt64());
        var updated = await Json(await Write(client, $"/savings-goals/{id}", new {
            name = "Trip", targetMinor = 5000, plannedMinor = 200, status = "Suspended"
        }, method: HttpMethod.Put));
        Assert.Equal(100, updated.GetProperty("savedMinor").GetInt64());
        Assert.Equal(9900, (await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"))
            .GetProperty("safeToSpendMinor").GetInt64());
        Assert.Single((await client.GetFromJsonAsync<JsonElement>($"/api/v1/savings-goals/{id}/contributions")).EnumerateArray());
    }
    [Fact]
    public async Task OtherUserCannotReadOrMutateSavingsGoal()
    {
        using var owner = fixture.Client(Guid.NewGuid()); using var stranger = fixture.Client(Guid.NewGuid());
        await Setup(owner, 10000); await Setup(stranger, 10000);
        var goal = await Json(await Write(owner, "/savings-goals", new { name = "Private", targetMinor = 5000 }));
        var id = goal.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/savings-goals/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Write(stranger, $"/savings-goals/{id}/contributions", new { amountMinor = 100 })).StatusCode);
        Assert.Empty((await stranger.GetFromJsonAsync<JsonElement>("/api/v1/savings-goals")).EnumerateArray());
    }
    [Fact]
    public async Task SavingsCorrectionsAreImmutableAndCannotExceedOriginal()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        var goal = await Json(await Write(client, "/savings-goals", new {
            name = "Buffer", targetMinor = 5000, plannedMinor = 500
        }));
        var id = goal.GetProperty("id").GetGuid();
        (await Write(client, $"/savings-goals/{id}/contributions", new { amountMinor = 500 })).EnsureSuccessStatusCode();
        var ledger = await client.GetFromJsonAsync<JsonElement>($"/api/v1/savings-goals/{id}/contributions");
        var contributionId = ledger[0].GetProperty("id").GetGuid();
        var corrected = await Json(await Write(client, $"/savings-contributions/{contributionId}/correct", new {
            amountMinor = 200, reason = "Recorded too much"
        }));
        Assert.Equal(300, corrected.GetProperty("savedMinor").GetInt64());
        Assert.Equal(200, corrected.GetProperty("plannedMinor").GetInt64());
        Assert.Equal(9700, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/savings-contributions/{contributionId}/correct", new {
            amountMinor = 400, reason = "Excess correction"
        })).StatusCode);
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>($"/api/v1/savings-goals/{id}/contributions")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/savings-goals/{id}/contributions", new {
            amountMinor = 5000
        })).StatusCode);
    }
    [Fact]
    public async Task PlanVersionsRejectStaleAcceptanceAndKeepOverrideHistory()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Setup(client, 1000);
        (await Write(client, "/expenses", new { name = "Rent", amountMinor = 300, firstOn = Future,
            frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        (await Write(client, "/expenses", new { name = "Dining", amountMinor = 200, firstOn = Future,
            frequency = "Once", essential = false })).EnsureSuccessStatusCode();
        var first = await Json(await Write(client, "/plans/proposals?horizonEnd=" + Future, new { }));
        var proposalId = first.GetProperty("id").GetGuid();
        var hash = first.GetProperty("inputHash").GetString();
        var acceptKey = Guid.NewGuid();
        var accepted = await Json(await Write(client, "/plans/accept", new { proposalId, inputHash = hash }, acceptKey));
        var acceptedId = accepted.GetProperty("id").GetGuid();
        Assert.Equal(1, accepted.GetProperty("calculationVersion").GetInt32());
        var replay = await Json(await Write(client, "/plans/accept", new { proposalId, inputHash = hash }, acceptKey));
        Assert.Equal(acceptedId, replay.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, "/plans/accept", new { proposalId, inputHash = hash })).StatusCode);
        var obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var optionalId = obligations.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Dining")
            .GetProperty("id").GetGuid();
        var overrideInput = new { acceptedId, inputHash = hash, obligationId = optionalId, confirmedMinor = 100, reason = "Save for rent" };
        var preview = await client.PostAsJsonAsync("/api/v1/plans/override-preview", overrideInput);
        preview.EnsureSuccessStatusCode();
        Assert.Equal(200, (await Json(preview)).GetProperty("before").GetProperty("confirmedMinor").GetInt64());
        var changed = await Json(await Write(client, "/plans/override-confirm", overrideInput));
        Assert.Equal(100, changed.GetProperty("snapshot").GetProperty("funding").EnumerateArray()
            .Single(x => x.GetProperty("obligationId").GetGuid() == optionalId).GetProperty("confirmedMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, "/plans/override-confirm", overrideInput)).StatusCode);
        var history = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/history");
        Assert.Equal(new[] { "proposed", "superseded", "accepted" }, history.EnumerateArray()
            .Select(x => x.GetProperty("status").GetString()));
        Assert.Equal(0, obligations.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == optionalId)
            .GetProperty("paidMinor").GetInt64());
    }
    [Fact]
    public async Task RiskyOverrideDisclosesEssentialShortfallWithoutEditingCreditorFacts()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Setup(client, 100);
        (await Write(client, "/expenses", new { name = "Food", amountMinor = 100, firstOn = Future,
            frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        (await Write(client, "/expenses", new { name = "Optional", amountMinor = 100, firstOn = Future,
            frequency = "Once", essential = false })).EnsureSuccessStatusCode();
        var items = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var optional = items.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Optional").GetProperty("id").GetGuid();
        var essential = items.EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Food").GetProperty("id").GetGuid();
        var proposed = await Json(await Write(client, "/plans/proposals?horizonEnd=" + Future, new { }));
        var accepted = await Json(await Write(client, "/plans/accept", new {
            proposalId = proposed.GetProperty("id").GetGuid(), inputHash = proposed.GetProperty("inputHash").GetString()
        }));
        var input = new { acceptedId = accepted.GetProperty("id").GetGuid(),
            inputHash = accepted.GetProperty("inputHash").GetString(), obligationId = optional,
            confirmedMinor = 100, reason = "Prioritize optional expense" };
        var preview = await client.PostAsJsonAsync("/api/v1/plans/override-preview", input);
        preview.EnsureSuccessStatusCode();
        var impact = await Json(preview);
        Assert.True(impact.GetProperty("createsShortfall").GetBoolean());
        Assert.Equal(100, impact.GetProperty("affected")[0].GetProperty("shortfallMinor").GetInt64());
        Assert.Equal(essential, impact.GetProperty("affected")[0].GetProperty("obligationId").GetGuid());
        (await Write(client, "/plans/override-confirm", input)).EnsureSuccessStatusCode();
        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        Assert.All(after.EnumerateArray(), x => {
            Assert.Equal(100, x.GetProperty("amountMinor").GetInt64());
            Assert.Equal(0, x.GetProperty("paidMinor").GetInt64());
        });
    }
    [Fact]
    public async Task IncomeConfirmationMakesOldProposalStale()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Setup(client, 100);
        (await Write(client, "/income-sources", new { name = "Wages", amountMinor = 200,
            firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var proposed = await Json(await Write(client, "/plans/proposals?horizonEnd=" + Future, new { }));
        var income = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var incomeId = income[0].GetProperty("id").GetGuid();
        (await Write(client, $"/income-events/{incomeId}/confirm", new { })).EnsureSuccessStatusCode();
        var result = await Write(client, "/plans/accept", new {
            proposalId = proposed.GetProperty("id").GetGuid(), inputHash = proposed.GetProperty("inputHash").GetString()
        });
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/plans/accepted")).StatusCode);
    }
    [Fact]
    public async Task ReservationStatusAndConsumptionRemainAuditable()
    {
        using var client = fixture.Client(Guid.NewGuid());
        await Setup(client, 10000);
        (await Write(client, "/expenses", new { name = "Utilities", amountMinor = 2000,
            firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{id}/reservation", new { amountMinor = 1500 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var before = (await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"));
        Assert.Equal(8000, before.GetProperty("safeToSpendMinor").GetInt64());
        (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 500 })).EnsureSuccessStatusCode();
        var item = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0];
        Assert.Equal(1000, item.GetProperty("reservedMinor").GetInt64());
        Assert.Equal(9500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var statuses = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations/statuses");
        Assert.Equal("partially_funded", statuses[0].GetProperty("status").GetString());
        var history = await client.GetFromJsonAsync<JsonElement>($"/api/v1/obligations/{id}/reservation-history");
        Assert.Equal(2, history.GetArrayLength());
    }
    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body, Guid? key = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return await client.SendAsync(request);
    }
    private static async Task Setup(HttpClient client, long cash = 100000) =>
        Assert.Equal(HttpStatusCode.OK, (await Write(client, "/me", new { availableMinor = cash, bufferMinor = 0, plannedSavingsMinor = 0 })).StatusCode);
    private static async Task<JsonElement> Json(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<JsonElement>());
    private static string Future => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime).AddDays(2).ToString("yyyy-MM-dd");
    [Fact] public async Task MissingTokenCannotReadFinancialRecords() => Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client().GetAsync("/api/v1/debts")).StatusCode);
    [Theory]
    [InlineData("wrong-audience", "authenticated", false, false, false)]
    [InlineData("authenticated", null, false, false, false)]
    [InlineData("authenticated", "authenticated", true, false, false)]
    [InlineData("authenticated", "authenticated", false, true, false)]
    [InlineData("authenticated", "authenticated", false, false, true)]
    public async Task InvalidTokensRejected(string audience, string? role, bool expired, bool wrongKey, bool anonymous)
    {
        using var client = fixture.Client(Guid.NewGuid(), audience, role, expired, wrongKey, anonymous);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/debts")).StatusCode);
    }
    [Fact]
    public async Task WrongIssuerIsRejected()
    {
        using var client = fixture.Client(Guid.NewGuid(), issuer: "https://untrusted.example/auth/v1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/debts")).StatusCode);
    }
    [Fact]
    public async Task CrossUserReadsWritesAndForeignKeysAreRejected()
    {
        var owner = Guid.NewGuid(); using var alice = fixture.Client(owner); using var bob = fixture.Client(Guid.NewGuid());
        await Setup(alice); await Setup(bob);
        (await Write(alice, "/expenses", new { name = "Rent", amountMinor = 10000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var items = await alice.GetFromJsonAsync<JsonElement>("/api/v1/obligations"); var id = items[0].GetProperty("id").GetGuid();
        Assert.Equal(0, (await bob.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/obligations/{id}/pay", new { amountMinor = 100 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/obligations/{id}/reservation", new { amountMinor = 100 }, method: HttpMethod.Put)).StatusCode);
        await fixture.CheckOwnershipConstraint(Guid.NewGuid(), id);
    }
    [Fact]
    public async Task ConcurrentRetriesRecordExactlyOnePaymentAndAudit()
    {
        var user = Guid.NewGuid();
        using var client = fixture.Client(user); await Setup(client);
        (await Write(client, "/expenses", new { name = "Rent", amountMinor = 10000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{id}/reservation", new { amountMinor = 10000 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var key = Guid.NewGuid();
        var factsBefore = await fixture.ChangeRecordCounts(user);
        var results = await Task.WhenAll(Write(client, $"/obligations/{id}/pay", new { amountMinor = 5000 }, key), Write(client, $"/obligations/{id}/pay", new { amountMinor = 5000 }, key));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal((await Json(results[0])).GetProperty("id").GetGuid(), (await Json(results[1])).GetProperty("id").GetGuid());
        Assert.Equal((factsBefore.Audits + 2, factsBefore.Receipts + 1), await fixture.ChangeRecordCounts(user));
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).GetArrayLength());
        Assert.Equal(1, await fixture.PaymentAuditCount(user));
        var wallet = await client.GetFromJsonAsync<JsonElement>("/api/v1/me"); Assert.Equal(95000, wallet.GetProperty("availableMinor").GetInt64());
        var item = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0]; Assert.Equal(5000, item.GetProperty("reservedMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 4000 }, key)).StatusCode);
        var forecast = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"); Assert.Equal(90000, forecast.GetProperty("safeToSpendMinor").GetInt64());
    }
    [Fact]
    public async Task AnotherUserCannotCorrectPayment()
    {
        using var alice = fixture.Client(Guid.NewGuid()); using var bob = fixture.Client(Guid.NewGuid());
        await Setup(alice); await Setup(bob);
        (await Write(alice, "/expenses", new { name = "Rent", amountMinor = 1000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await alice.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Write(alice, $"/obligations/{id}/pay", new { amountMinor = 100 }); payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/payments/{paymentId}/reverse", new { reason = "Not mine" })).StatusCode);
        Assert.Empty((await bob.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());
        Assert.Empty((await bob.GetFromJsonAsync<JsonElement>("/api/v1/payment-corrections")).EnumerateArray());
    }
    [Fact]
    public async Task DeficitCanBePartlyRecoveredWithoutChangingHistory()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100);
        (await Write(client, "/expenses", new { name = "Bill", amountMinor = 1000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1000, reportedActual = true, reason = "Paid bill" });
        payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 100, principalMinor = (long?)null, reason = "Refund" })).EnsureSuccessStatusCode();
        Assert.Equal(-800, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var corrected = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0];
        Assert.Equal(900, corrected.GetProperty("amountMinor").GetInt64());
        Assert.Equal(900, corrected.GetProperty("paidMinor").GetInt64());
        (await Write(client, "/income-sources", new { name = "Wages", amountMinor = 200, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var incomeId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/income-events/{incomeId}/confirm", new { })).EnsureSuccessStatusCode();
        Assert.Equal(-600, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
    }
    [Fact]
    public async Task FinalActualBelowEstimateClosesPlannedExpense()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/expenses", new { name = "Power", amountMinor = 2000, firstOn = Future, frequency = "Once", essential = true, isVariable = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{id}/reservation", new { amountMinor = 2000 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1500, reportedActual = true, reason = "Final bill" })).EnsureSuccessStatusCode();
        var item = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0];
        Assert.Equal(2000, item.GetProperty("originalEstimateMinor").GetInt64());
        Assert.Equal(1500, item.GetProperty("amountMinor").GetInt64());
        Assert.Equal(-500, item.GetProperty("actualVarianceMinor").GetInt64());
        Assert.Equal(0, item.GetProperty("reservedMinor").GetInt64());
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current")).GetProperty("breakdown").GetProperty("essentialsMinor").GetInt64());
    }
    [Fact]
    public async Task PartialRefundsCannotExceedOriginalPayment()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/expenses", new { name = "Transport", amountMinor = 3000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 2000 }); payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 500, principalMinor = (long?)null, reason = "Merchant refund" })).EnsureSuccessStatusCode();
        (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Adjustment", amountMinor = 1000, principalMinor = (long?)null, reason = "Correct actual amount" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 600, principalMinor = (long?)null, reason = "Too much" })).StatusCode);
        Assert.Equal(9500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("paidMinor").GetInt64());
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payment-corrections")).GetArrayLength());
    }
    [Fact]
    public async Task ReservationHistoryIsTenantScopedAndConsumptionIsAtomic()
    {
        using var owner = fixture.Client(Guid.NewGuid()); using var stranger = fixture.Client(Guid.NewGuid());
        await Setup(owner, 10000); await Setup(stranger);
        (await Write(owner, "/expenses", new { name = "Bill", amountMinor = 2000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await owner.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/obligations/{id}/reservation-history")).StatusCode);
        (await Write(owner, $"/obligations/{id}/reservation", new { amountMinor = 1500 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        Assert.Equal(10000, (await owner.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        (await Write(owner, $"/obligations/{id}/pay", new { amountMinor = 500 })).EnsureSuccessStatusCode();
        var item = (await owner.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0];
        Assert.Equal(1000, item.GetProperty("reservedMinor").GetInt64());
        Assert.Equal(500, item.GetProperty("paidMinor").GetInt64());
        Assert.Equal(9500, (await owner.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var history = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/obligations/{id}/reservation-history");
        Assert.Equal(2, history.GetArrayLength());
        Assert.Equal("ReservationSet", history[0].GetProperty("action").GetString());
        Assert.Equal("ReservationConsumed", history[1].GetProperty("action").GetString());
        Assert.Equal(500, JsonDocument.Parse(history[1].GetProperty("dataJson").GetString()!).RootElement.GetProperty("consumedMinor").GetInt64());
    }
    [Fact]
    public async Task ExtraDebtPaymentCannotSpendProtectedMoney()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 50000, minimumMinor = 3000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Once" })).EnsureSuccessStatusCode();
        (await Write(client, "/expenses", new { name = "Food", amountMinor = 4000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var debtId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("id").GetGuid();
        var guidance = await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debtId}/extra-payment-guidance");
        Assert.Equal(3000, guidance.GetProperty("suggestedExtraRepaymentMinor").GetInt64());
        using var other = fixture.Client(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/debts/{debtId}/extra-payment-guidance")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/debts/{debtId}/extra-payment", new { amountMinor = 4000, principalMinor = 4000 })).StatusCode);
        (await Write(client, $"/debts/{debtId}/extra-payment", new { amountMinor = 3000, principalMinor = 3000 })).EnsureSuccessStatusCode();
        var debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(47000, debt.GetProperty("balanceMinor").GetInt64());
        Assert.Equal(7000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        guidance = await client.GetFromJsonAsync<JsonElement>($"/api/v1/debts/{debtId}/extra-payment-guidance");
        Assert.Equal(0, guidance.GetProperty("suggestedExtraRepaymentMinor").GetInt64());
    }
    [Fact]
    public async Task ReportedOverspendAndReversalKeepOriginalPayment()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 1000);
        (await Write(client, "/expenses", new { name = "Electricity", amountMinor = 1000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1200 })).StatusCode);
        var key = Guid.NewGuid();
        var response = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1200, reportedActual = true, reason = "Actual bill" }, key);
        response.EnsureSuccessStatusCode();
        (await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1200, reportedActual = true, reason = "Actual bill" }, key)).EnsureSuccessStatusCode();
        var paymentId = (await Json(response)).GetProperty("id").GetGuid();
        var item = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0];
        Assert.Equal(1000, item.GetProperty("originalEstimateMinor").GetInt64());
        Assert.Equal(1200, item.GetProperty("paidMinor").GetInt64());
        Assert.Equal(-200, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var forecast = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current");
        Assert.Equal(0, forecast.GetProperty("safeToSpendMinor").GetInt64());
        Assert.NotEmpty(forecast.GetProperty("shortages").EnumerateArray());
        (await Write(client, $"/payments/{paymentId}/reverse", new { reason = "Duplicate bill" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/payments/{paymentId}/reverse", new { reason = "Duplicate bill" })).StatusCode);
        Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());
        Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/payment-corrections")).EnumerateArray());
        Assert.Equal(1000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
    }
    [Fact]
    public async Task DebtRefundRestoresOnlyStatedPrincipal()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 10000, minimumMinor = 1000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Once" })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var payment = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1000, principalMinor = 800, interestMinor = 200 });
        payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 400, principalMinor = 300, reason = "Creditor refund" })).EnsureSuccessStatusCode();
        Assert.Equal(9500, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("balanceMinor").GetInt64());
        Assert.Equal(9400, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, $"/payments/{paymentId}/correct", new { kind = "Refund", amountMinor = 600, principalMinor = 600, reason = "Bad allocation" })).StatusCode);
    }
    [Fact]
    public async Task DebtStatementCorrectionIsAuditedAndTenantScoped()
    {
        using var alice = fixture.Client(Guid.NewGuid()); using var bob = fixture.Client(Guid.NewGuid());
        await Setup(alice); await Setup(bob);
        (await Write(alice, "/debts", new { name = "Loan", balanceMinor = 10000, minimumMinor = 1000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Once" })).EnsureSuccessStatusCode();
        var id = (await alice.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await Write(bob, $"/debts/{id}/balance-correction", new { newBalanceMinor = 9000, reason = "Statement" })).StatusCode);
        (await Write(alice, $"/debts/{id}/balance-correction", new { newBalanceMinor = 9000, reason = "Statement" })).EnsureSuccessStatusCode();
        var correction = (await alice.GetFromJsonAsync<JsonElement>("/api/v1/debt-balance-corrections"))[0];
        Assert.Equal(10000, correction.GetProperty("previousBalanceMinor").GetInt64());
        Assert.Equal(9000, correction.GetProperty("newBalanceMinor").GetInt64());
        Assert.Empty((await bob.GetFromJsonAsync<JsonElement>("/api/v1/debt-balance-corrections")).EnumerateArray());
    }
    [Fact]
    public async Task SettledDebtStopsForecastingMinimumsAndReappearsAfterReversal()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 10000);
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 1000, minimumMinor = 1000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Monthly" })).EnsureSuccessStatusCode();
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .OrderBy(x => x.GetProperty("dueOn").GetString()).First();
        var id = obligation.GetProperty("id").GetGuid();
        var debtId = obligation.GetProperty("debtId").GetGuid();
        var payment = await Write(client, $"/obligations/{id}/pay", new { amountMinor = 1000, principalMinor = 1000 });
        payment.EnsureSuccessStatusCode();
        var paymentId = (await Json(payment)).GetProperty("id").GetGuid();
        var scheduled = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .First(x => x.GetProperty("id").GetGuid() != id && x.GetProperty("debtId").GetGuid() == debtId);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/obligations/{scheduled.GetProperty("id").GetGuid()}/reservation",
            new { amountMinor = 100 }, method: HttpMethod.Put)).StatusCode);
        var settled = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current");
        Assert.DoesNotContain(settled.GetProperty("timeline").EnumerateArray(), x =>
            x.GetProperty("debtId").ValueKind != JsonValueKind.Null && x.GetProperty("debtId").GetGuid() == debtId);
        (await Write(client, $"/payments/{paymentId}/reverse", new { reason = "Creditor reversed payment" })).EnsureSuccessStatusCode();
        var restored = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current");
        Assert.Contains(restored.GetProperty("timeline").EnumerateArray(), x =>
            x.GetProperty("debtId").ValueKind != JsonValueKind.Null && x.GetProperty("debtId").GetGuid() == debtId);
    }
    [Fact]
    public async Task DebtFutureEditKeepsConfirmedHistory()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100000);
        (await Write(client, "/debts", new { name = "Loan", balanceMinor = 50000, minimumMinor = 3000, annualRateBps = (int?)null,
            dueOn = Future, type = "Loan", frequency = "Monthly" })).EnsureSuccessStatusCode();
        var debtId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("id").GetGuid();
        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var first = before.EnumerateArray().OrderBy(x => x.GetProperty("dueOn").GetString()).First().GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 1000, principalMinor = 900, interestMinor = 100 })).EnsureSuccessStatusCode();
        var next = DateOnly.Parse(Future).AddMonths(1).ToString("yyyy-MM-dd");
        (await Write(client, $"/debts/{debtId}/future", new { minimumMinor = 4000, dueOn = next, annualRateBps = (int?)null,
            type = "Loan", frequency = "Monthly" }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var preserved = after.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == first);
        Assert.Equal(1000, preserved.GetProperty("paidMinor").GetInt64());
        Assert.False(preserved.GetProperty("isCancelled").GetBoolean());
        Assert.Contains(after.EnumerateArray(), x => x.GetProperty("amountMinor").GetInt64() == 4000 && !x.GetProperty("isCancelled").GetBoolean());
    }
    [Fact]
    public async Task DebtScheduleAndAllocationPreservePrincipalAndUnknownRates()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100000);
        (await Write(client, "/debts", new { name = "Card", balanceMinor = 50000, minimumMinor = 3000, annualRateBps = (int?)null,
            dueOn = Future, type = "CreditCard", frequency = "Monthly" })).EnsureSuccessStatusCode();
        var debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(JsonValueKind.Null, debt.GetProperty("annualRateBps").ValueKind);
        var obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        Assert.True(obligations.GetArrayLength() >= 2);
        var first = obligations.EnumerateArray().OrderBy(x => x.GetProperty("dueOn").GetString()).First().GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 1000 })).StatusCode);
        (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 1000, principalMinor = 800, interestMinor = 200, feesMinor = 0 })).EnsureSuccessStatusCode();
        debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(49200, debt.GetProperty("balanceMinor").GetInt64());
        (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 500, allocationUnknown = true })).EnsureSuccessStatusCode();
        debt = (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0];
        Assert.Equal(49200, debt.GetProperty("balanceMinor").GetInt64());
    }
    [Fact]
    public async Task FutureExpenseEditPreservesPaidFactsAndReservations()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100000);
        (await Write(client, "/expenses", new { name = "Electricity", amountMinor = 20000, firstOn = Future, frequency = "Monthly", essential = true, category = "Utilities", isVariable = true })).EnsureSuccessStatusCode();
        var obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var ordered = obligations.EnumerateArray().OrderBy(x => x.GetProperty("dueOn").GetString()).ToList();
        var first = ordered[0].GetProperty("id").GetGuid();
        var second = ordered[1].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{first}/pay", new { amountMinor = 5000 })).EnsureSuccessStatusCode();
        (await Write(client, $"/obligations/{second}/reservation", new { amountMinor = 10000 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/expenses/{first}/future", new { amountMinor = 5000, essential = true, category = "Utilities", isVariable = true }, method: HttpMethod.Put)).StatusCode);
        (await Write(client, $"/expenses/{first}/future", new { amountMinor = 25000, essential = false, category = "Home", isVariable = true }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        obligations = await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations");
        var paid = obligations.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == first);
        var future = obligations.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == second);
        Assert.Equal(20000, paid.GetProperty("amountMinor").GetInt64());
        Assert.Equal(25000, future.GetProperty("amountMinor").GetInt64());
        Assert.Equal(5000, paid.GetProperty("paidMinor").GetInt64());
        Assert.Equal(10000, future.GetProperty("reservedMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/expenses/{first}/cancel-future", new { })).StatusCode);
    }
    [Fact]
    public async Task IncomeConfirmationIsIdempotentAndChangesConfirmedCashOnce()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 0);
        (await Write(client, "/income-sources", new { name = "Salary", amountMinor = 12345, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"); Assert.Equal(0, before.GetProperty("safeToSpendMinor").GetInt64());
        var key = Guid.NewGuid(); (await Write(client, $"/income-events/{id}/confirm", new { }, key)).EnsureSuccessStatusCode();
        (await Write(client, $"/income-events/{id}/confirm", new { }, key)).EnsureSuccessStatusCode();
        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current"); Assert.Equal(12345, after.GetProperty("safeToSpendMinor").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/income-events/{id}/confirm", new { })).StatusCode);
    }
    [Fact]
    public async Task IncomeReceiptPreservesExpectedAmountAndAddsActualAmountOnce()
    {
        var owner = Guid.NewGuid(); using var client = fixture.Client(owner); await Setup(client, 0);
        (await Write(client, "/income-sources", new { name = "Salary", amountMinor = 2_000_000, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var expected = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0];
        var id = expected.GetProperty("id").GetGuid(); var expectedOn = expected.GetProperty("expectedOn").GetString();
        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current");
        Assert.Equal(0, before.GetProperty("confirmedAvailableMinor").GetInt64());
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);
        var key = Guid.NewGuid(); var body = new { actualAmountMinor = 1_950_000, receivedOn = today.ToString("yyyy-MM-dd") };
        (await Write(client, $"/income-events/{id}/receive", body, key)).EnsureSuccessStatusCode();
        (await Write(client, $"/income-events/{id}/receive", body, key)).EnsureSuccessStatusCode();
        Assert.Equal(1_950_000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var received = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0];
        Assert.Equal(2_000_000, received.GetProperty("amountMinor").GetInt64());
        Assert.Equal(1_950_000, received.GetProperty("actualAmountMinor").GetInt64());
        Assert.Equal(today.ToString("yyyy-MM-dd"), received.GetProperty("receivedOn").GetString());
        Assert.Equal(expectedOn, received.GetProperty("expectedOn").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/income-events/{id}/receive", new { actualAmountMinor = 1_900_000, receivedOn = today.ToString("yyyy-MM-dd") }, key)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/income-events/{id}/receive", body)).StatusCode);
    }
    [Fact]
    public async Task FutureIncomeCanBeEditedAndCancelledWithoutEnteringForecast()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 100_000);
        (await Write(client, "/income-sources", new { name = "Bonus", amountMinor = 50_000, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var id = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        var revisedDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime).AddDays(3);
        (await Write(client, $"/income-events/{id}", new { amountMinor = 60_000, expectedOn = revisedDate.ToString("yyyy-MM-dd") }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var revised = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0];
        Assert.Equal(60_000, revised.GetProperty("amountMinor").GetInt64());
        Assert.Equal(revisedDate.ToString("yyyy-MM-dd"), revised.GetProperty("expectedOn").GetString());
        (await Write(client, $"/income-events/{id}", new { }, method: HttpMethod.Delete)).EnsureSuccessStatusCode();
        var cancelled = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0];
        Assert.NotEqual(JsonValueKind.Null, cancelled.GetProperty("cancelledAt").ValueKind);
        Assert.DoesNotContain((await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current")).GetProperty("timeline").EnumerateArray(), x => x.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(client, $"/income-events/{id}", new { amountMinor = 1, expectedOn = revisedDate.ToString("yyyy-MM-dd") }, method: HttpMethod.Put)).StatusCode);
    }
    [Fact]
    public async Task CursorPagesReturnEachTenantRecordOnceInStableUuidOrder()
    {
        using var client = fixture.Client(Guid.NewGuid()); using var other = fixture.Client(Guid.NewGuid()); await Setup(client);
        for (var index = 0; index < 3; index++)
            (await Write(client, "/income-sources", new { name = $"Source {index}", amountMinor = 1000 + index, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var first = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events/page?limit=2");
        Assert.Equal(2, first.GetProperty("items").GetArrayLength());
        var cursor = first.GetProperty("nextCursor").GetString(); Assert.NotNull(cursor);
        var second = await client.GetFromJsonAsync<JsonElement>($"/api/v1/income-events/page?limit=2&afterId={cursor}");
        Assert.Equal(1, second.GetProperty("items").GetArrayLength());
        var ids = first.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid())
            .Concat(second.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid())).ToArray();
        Assert.Equal(3, ids.Distinct().Count());
        Assert.Null(second.GetProperty("nextCursor").GetString());
        var foreign = await other.GetFromJsonAsync<JsonElement>("/api/v1/income-events/page?limit=2");
        Assert.Empty(foreign.GetProperty("items").EnumerateArray());
    }
    [Fact]
    public async Task IncomeSourceEditingAndStoppingOnlyAffectExpectedEvents()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 0);
        var created = await Json(await Write(client, "/income-sources", new { name = "Contract work", amountMinor = 80_000, firstOn = Future, frequency = "Weekly" }));
        var sourceId = created.GetProperty("id").GetGuid();
        var eventsBefore = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var receivedId = eventsBefore[0].GetProperty("id").GetGuid();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);
        (await Write(client, $"/income-events/{receivedId}/receive", new { actualAmountMinor = 75_000, receivedOn = today.ToString("yyyy-MM-dd") })).EnsureSuccessStatusCode();

        var source = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-sources"))[0];
        Assert.Equal(sourceId, source.GetProperty("id").GetGuid());
        Assert.Equal("Weekly", source.GetProperty("frequency").GetString());
        Assert.True(source.GetProperty("active").GetBoolean());
        (await Write(client, $"/income-sources/{sourceId}", new { name = "Contract work", amountMinor = 90_000, active = true }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var beforeStop = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var received = Assert.Single(beforeStop.EnumerateArray(), item => item.GetProperty("id").GetGuid() == receivedId);
        Assert.Equal(80_000, received.GetProperty("amountMinor").GetInt64());
        Assert.Equal(75_000, received.GetProperty("actualAmountMinor").GetInt64());
        Assert.Equal(today.ToString("yyyy-MM-dd"), received.GetProperty("receivedOn").GetString());
        Assert.All(beforeStop.EnumerateArray().Where(item => item.GetProperty("id").GetGuid() != receivedId),
            item => Assert.Equal(90_000, item.GetProperty("amountMinor").GetInt64()));
        (await Write(client, $"/income-sources/{sourceId}", new { name = "Contract work", amountMinor = 90_000, active = false }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var afterStop = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var receivedAfterStop = Assert.Single(afterStop.EnumerateArray(), item => item.GetProperty("id").GetGuid() == receivedId);
        Assert.Equal(JsonValueKind.Null, receivedAfterStop.GetProperty("cancelledAt").ValueKind);
        Assert.All(afterStop.EnumerateArray().Where(item => item.GetProperty("id").GetGuid() != receivedId),
            item => Assert.NotEqual(JsonValueKind.Null, item.GetProperty("cancelledAt").ValueKind));
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/v1/income-sources"))[0].GetProperty("active").GetBoolean());
        var forecast = await client.GetFromJsonAsync<JsonElement>("/api/v1/plans/current");
        Assert.DoesNotContain(forecast.GetProperty("timeline").EnumerateArray(), line => line.GetProperty("kind").GetString() == "ExpectedIncome");
    }
    [Fact]
    public async Task ExtendingAMaterializedIncomeHorizonDoesNotDuplicateDates()
    {
        using var client = fixture.Client(Guid.NewGuid()); await Setup(client, 0);
        var created = await Json(await Write(client, "/income-sources", new { name = "Pension", amountMinor = 100_000, firstOn = Future, frequency = "Monthly" }));
        var sourceId = created.GetProperty("id").GetGuid();
        var initial = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var datesBefore = initial.EnumerateArray().Select(x => x.GetProperty("expectedOn").GetString()).Order().ToArray();
        (await Write(client, $"/income-sources/{sourceId}/extend", new { })).EnsureSuccessStatusCode();
        (await Write(client, $"/income-sources/{sourceId}/extend", new { })).EnsureSuccessStatusCode();
        var expanded = await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events");
        var datesAfter = expanded.EnumerateArray().Select(x => x.GetProperty("expectedOn").GetString()).Order().ToArray();
        Assert.Equal(datesBefore, datesAfter);
        Assert.Equal(datesAfter.Length, datesAfter.Distinct().Count());
    }
    [Fact]
    public async Task WalletPreferencesAndCashCorrectionsAreAuditableAndIdempotent()
    {
        var user = Guid.NewGuid();
        using var client = fixture.Client(user);
        await Setup(client, 100000);
        (await Write(client, "/income-sources", new { name = "Salary", amountMinor = 5000, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        var incomeId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/income-events/{incomeId}/confirm", new { })).EnsureSuccessStatusCode();
        (await Write(client, "/expenses", new { name = "Groceries", amountMinor = 1000, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var obligationId = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/obligations/{obligationId}/pay", new { amountMinor = 1000 })).EnsureSuccessStatusCode();
        Assert.Equal(104000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());

        (await Write(client, "/me/preferences", new { bufferMinor = 25000, plannedSavingsMinor = 10000 }, method: HttpMethod.Put)).EnsureSuccessStatusCode();
        var wallet = await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.Equal("PHP", wallet.GetProperty("currency").GetString());
        Assert.Equal("Asia/Manila", wallet.GetProperty("timezone").GetString());
        Assert.Equal(25000, wallet.GetProperty("bufferMinor").GetInt64());
        Assert.Equal(10000, wallet.GetProperty("plannedSavingsMinor").GetInt64());
        Assert.Equal(104000, wallet.GetProperty("availableMinor").GetInt64());

        using var unsupported = await Write(client, "/me/preferences", new { bufferMinor = 0, plannedSavingsMinor = 0, currency = "USD", timezone = "UTC" }, method: HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
        Assert.Equal("UNSUPPORTED_PREFERENCES", (await Json(unsupported)).GetProperty("error").GetProperty("code").GetString());

        var key = Guid.NewGuid();
        var before = await fixture.ChangeRecordCounts(user);
        var first = await Write(client, "/me/adjustments", new { availableMinor = 80000, reason = "Bank balance correction" }, key);
        var retry = await Write(client, "/me/adjustments", new { availableMinor = 80000, reason = "Bank balance correction" }, key);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal((before.Audits + 1, before.Receipts + 1), await fixture.ChangeRecordCounts(user));
        Assert.Equal(80000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(5000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("amountMinor").GetInt64());
        Assert.Equal(1000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments"))[0].GetProperty("amountMinor").GetInt64());

        var events = await fixture.WalletAuditEvents(user);
        var adjustment = Assert.Single(events, e => e.Action == "AvailableCashAdjusted");
        Assert.Equal("Bank balance correction", adjustment.Reason);
        using var details = JsonDocument.Parse(adjustment.DataJson!);
        Assert.Equal(104000, details.RootElement.GetProperty("previousAvailableMinor").GetInt64());
        Assert.Equal(80000, details.RootElement.GetProperty("newAvailableMinor").GetInt64());
        Assert.Single(events, e => e.Action == "WalletPreferencesUpdated");

        var conflict = await Write(client, "/me/adjustments", new { availableMinor = 70000, reason = "Different target" }, key);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var invalidReason = await Write(client, "/me/adjustments", new { availableMinor = 70000, reason = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, invalidReason.StatusCode);
    }
    [Fact]
    public async Task MissingKeyNegativeMoneyAndUndefinedFrequencyAreRejected()
    {
        using var client = fixture.Client(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/me", new { availableMinor = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, "/me", new { availableMinor = -1, bufferMinor = 0, plannedSavingsMinor = 0 })).StatusCode);
        await Setup(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(client, "/income-sources", new { name = "Salary", amountMinor = 100, firstOn = Future, frequency = 99 })).StatusCode);
    }
    [Fact]
    public async Task RejectedDebtPaymentPreservesCashDebtObligationAuditAndRetryKey()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Setup(client, 1000);
        (await Write(client, "/debts", new { name = "Rollback loan", balanceMinor = 5000, minimumMinor = 2000, annualRateBps = 0, dueOn = Future })).EnsureSuccessStatusCode();
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var cashBefore = await client.GetStringAsync("/api/v1/me");
        var debtBefore = await client.GetStringAsync("/api/v1/debts");
        var obligationBefore = await client.GetStringAsync("/api/v1/obligations");
        var countsBefore = await fixture.ChangeRecordCounts(owner);
        var key = Guid.NewGuid();
        using var rejected = await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 2000 }, key);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal("INSUFFICIENT_CASH", (await Json(rejected)).GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(cashBefore, await client.GetStringAsync("/api/v1/me"));
        Assert.Equal(debtBefore, await client.GetStringAsync("/api/v1/debts"));
        Assert.Equal(obligationBefore, await client.GetStringAsync("/api/v1/obligations"));
        Assert.Equal(countsBefore, await fixture.ChangeRecordCounts(owner));
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());

        (await Write(client, "/income-sources", new { name = "Fixture income", amountMinor = 5000, firstOn = Future, frequency = "Once" })).EnsureSuccessStatusCode();
        Assert.Equal(1000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var income = (await client.GetFromJsonAsync<JsonElement>("/api/v1/income-events"))[0].GetProperty("id").GetGuid();
        (await Write(client, $"/income-events/{income}/confirm", new { })).EnsureSuccessStatusCode();
        using var successful = await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 2000, principalMinor = 2000 }, key);
        Assert.Equal(HttpStatusCode.OK, successful.StatusCode);
        (await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 2000, principalMinor = 2000 }, key)).EnsureSuccessStatusCode();
        Assert.Equal(4000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        Assert.Equal(3000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/debts"))[0].GetProperty("balanceMinor").GetInt64());
        Assert.Equal(2000, (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("paidMinor").GetInt64());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).GetArrayLength());
        Assert.Equal(1, await fixture.PaymentAuditCount(owner));
    }
    [Fact]
    public async Task DatabaseFailureRollsBackCashPaymentAuditAndReceiptTogether()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Setup(client, 1000);
        (await Write(client, "/expenses", new { name = "Rollback fixture", amountMinor = 300, firstOn = Future, frequency = "Once", essential = true })).EnsureSuccessStatusCode();
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations"))[0].GetProperty("id").GetGuid();
        var walletBefore = await client.GetStringAsync("/api/v1/me");
        var obligationBefore = await client.GetStringAsync("/api/v1/obligations");
        var countsBefore = await fixture.ChangeRecordCounts(owner);
        var key = Guid.NewGuid();
        await fixture.FailMutationDuringSave(owner, obligation, key);
        Assert.Equal(walletBefore, await client.GetStringAsync("/api/v1/me"));
        Assert.Equal(obligationBefore, await client.GetStringAsync("/api/v1/obligations"));
        Assert.Equal(countsBefore, await fixture.ChangeRecordCounts(owner));
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/v1/payments")).EnumerateArray());
        (await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 100 }, key)).EnsureSuccessStatusCode();
        Assert.Equal(900, (await client.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("availableMinor").GetInt64());
        var payment = (await client.GetFromJsonAsync<JsonElement>("/api/v1/payments"))[0];
        Assert.Equal(owner, payment.GetProperty("userId").GetGuid());
        Assert.Equal(100, payment.GetProperty("amountMinor").GetInt64());
        Assert.Equal(TimeSpan.Zero, payment.GetProperty("confirmedAt").GetDateTimeOffset().Offset);
        Assert.Equal(1, await fixture.PaymentAuditCount(owner));
    }
}
