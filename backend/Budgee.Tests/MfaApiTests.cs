using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Budgee.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Budgee.Tests;

public sealed class MfaFixture : ApiFixture
{
    public ConcurrentQueue<(string Email, string Code)> Sent { get; } = new();
    public bool FailDelivery { get; set; }
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:MfaRequired"] = "true",
            ["Smtp:Host"] = "smtp.example.test", ["Smtp:Username"] = "sender", ["Smtp:Password"] = "unused", ["Smtp:From"] = "codes@example.test"
        }));
        builder.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ILoginCodeSender>(new CapturingSender(this))));
    }
    private sealed class CapturingSender(MfaFixture fixture) : ILoginCodeSender
    {
        public Task Send(string email, string code, TimeSpan validFor, CancellationToken ct)
        {
            if (fixture.FailDelivery) throw new InvalidOperationException("smtp down");
            fixture.Sent.Enqueue((email, code));
            return Task.CompletedTask;
        }
    }
}

public sealed class MfaApiTests(MfaFixture fixture) : IClassFixture<MfaFixture>
{
    private HttpClient Session(Guid user, Guid session, string? email = "owner@example.test") => fixture.Client(user, editClaims: claims =>
    {
        claims.RemoveAll(c => c.Type == "session_id");
        claims.Add(new Claim("session_id", session.ToString()));
        if (email is not null) claims.Add(new Claim("email", email));
    });

    private static async Task<string> Code(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetProperty("code").GetString()!;

    private async Task<string> SendCode(HttpClient client, string email = "owner@example.test")
    {
        var response = await client.PostAsync("/api/v1/security/mfa/email/send", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return fixture.Sent.Last(x => x.Email == email).Code;
    }

    private Task<HttpResponseMessage> Verify(HttpClient client, string code) =>
        client.PostAsJsonAsync("/api/v1/security/mfa/email/verify", new { code });

    [Fact]
    public async Task MoneyEndpointsRequireTheEmailCodeAndThenWork()
    {
        var user = Guid.NewGuid();
        var client = Session(user, Guid.NewGuid());
        var blocked = await client.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("MFA_REQUIRED", await Code(blocked));

        var status = await client.GetFromJsonAsync<JsonElement>("/api/v1/security/session");
        Assert.False(status.GetProperty("verified").GetBoolean());
        Assert.Equal("o***@example.test", status.GetProperty("email").GetString());

        var sent = await client.PostAsync("/api/v1/security/mfa/email/send", null);
        var body = await sent.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("o***@example.test", body.GetProperty("sentTo").GetString());
        Assert.Equal(600, body.GetProperty("expiresInSeconds").GetInt32());
        var code = fixture.Sent.Last().Code;
        Assert.Matches("^[0-9]{6}$", code);

        var verified = await Verify(client, code);
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        var expires = (await verified.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("expiresAt").GetDateTimeOffset();
        Assert.InRange(expires - DateTimeOffset.UtcNow, TimeSpan.FromDays(15) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(15));

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/me")).StatusCode);
        // A code works once, and a verified session cannot ask for more codes.
        Assert.Equal("MFA_ALREADY_VERIFIED", await Code(await Verify(client, code)));
        Assert.Equal("MFA_ALREADY_VERIFIED", await Code(await client.PostAsync("/api/v1/security/mfa/email/send", null)));
    }

    [Fact]
    public async Task VerificationBelongsToOneSessionOnly()
    {
        var user = Guid.NewGuid();
        var first = Session(user, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, (await Verify(first, await SendCode(first))).StatusCode);
        var other = Session(user, Guid.NewGuid());
        Assert.Equal("MFA_REQUIRED", await Code(await other.GetAsync("/api/v1/me")));
        // Another user's session id cannot borrow this verification.
        Assert.Equal("MFA_REQUIRED", await Code(await Session(Guid.NewGuid(), Guid.NewGuid()).GetAsync("/api/v1/me")));
    }

    [Fact]
    public async Task WrongCodesAreLimitedAndCodesExpire()
    {
        var client = Session(Guid.NewGuid(), Guid.NewGuid());
        var code = await SendCode(client);
        var wrong = code == "000000" ? "111111" : "000000";
        Assert.Equal("CODE_FORMAT", await Code(await Verify(client, "12ab56")));
        for (var left = 4; left >= 1; left--)
        {
            var response = await Verify(client, wrong);
            Assert.Equal("CODE_INVALID", await Code(response));
            Assert.Contains($"{left} tr", await response.Content.ReadAsStringAsync());
        }
        Assert.Equal("CODE_EXPIRED", await Code(await Verify(client, wrong)));
        // The right code no longer works after five wrong tries.
        Assert.Equal("CODE_EXPIRED", await Code(await Verify(client, code)));

        var late = Session(Guid.NewGuid(), Guid.NewGuid(), "late@example.test");
        var lateCode = await SendCode(late, "late@example.test");
        await fixture.OwnerSql("UPDATE budgee.mfa_challenges SET \"ExpiresAt\" = now() - interval '1 second' WHERE \"ClosedAt\" IS NULL AND \"ExpiresAt\" > now()");
        Assert.Equal("CODE_EXPIRED", await Code(await Verify(late, lateCode)));
    }

    [Fact]
    public async Task ResendingIsThrottled()
    {
        var user = Guid.NewGuid();
        var client = Session(user, Guid.NewGuid(), "throttle@example.test");
        var first = await SendCode(client, "throttle@example.test");
        var tooSoon = await client.PostAsync("/api/v1/security/mfa/email/send", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, tooSoon.StatusCode);
        Assert.Equal("CODE_RESEND_WAIT", await Code(tooSoon));
        Assert.NotNull(tooSoon.Headers.RetryAfter);

        // A new code replaces the old one.
        await fixture.OwnerSql($"UPDATE budgee.mfa_challenges SET \"CreatedAt\" = \"CreatedAt\" - interval '2 minutes' WHERE \"UserId\" = '{user}'");
        var second = await SendCode(client, "throttle@example.test");
        if (first != second) Assert.Equal("CODE_INVALID", await Code(await Verify(client, first)));

        for (var i = 0; i < 3; i++)
        {
            await fixture.OwnerSql($"UPDATE budgee.mfa_challenges SET \"CreatedAt\" = \"CreatedAt\" - interval '2 minutes' WHERE \"UserId\" = '{user}'");
            await SendCode(client, "throttle@example.test");
        }
        await fixture.OwnerSql($"UPDATE budgee.mfa_challenges SET \"CreatedAt\" = \"CreatedAt\" - interval '2 minutes' WHERE \"UserId\" = '{user}'");
        var limited = await client.PostAsync("/api/v1/security/mfa/email/send", null);
        Assert.Equal("CODE_LIMIT", await Code(limited));
    }

    [Fact]
    public async Task SessionsEndAfterFifteenDaysEvenWhenRefreshed()
    {
        var user = Guid.NewGuid();
        var session = Guid.NewGuid();
        var client = Session(user, session);
        Assert.Equal(HttpStatusCode.OK, (await Verify(client, await SendCode(client))).StatusCode);
        await fixture.OwnerSql($"UPDATE budgee.auth_sessions SET \"VerifiedAt\" = now() - interval '15 days 1 minute', \"ExpiresAt\" = now() - interval '1 minute' WHERE \"SessionId\" = '{session}'");
        // A refreshed provider token keeps the same session id, so it stays ended.
        var refreshed = Session(user, session);
        var ended = await refreshed.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Unauthorized, ended.StatusCode);
        Assert.Equal("SESSION_EXPIRED", await Code(ended));
        Assert.Equal("SESSION_EXPIRED", await Code(await refreshed.GetAsync("/api/v1/security/session")));
        Assert.Equal("SESSION_EXPIRED", await Code(await refreshed.PostAsync("/api/v1/security/mfa/email/send", null)));
    }

    [Fact]
    public async Task DeliveryFailureDoesNotLeakDetails()
    {
        var client = Session(Guid.NewGuid(), Guid.NewGuid(), "fail@example.test");
        fixture.FailDelivery = true;
        try
        {
            var response = await client.PostAsync("/api/v1/security/mfa/email/send", null);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("CODE_SEND_FAILED", await Code(response));
        }
        finally { fixture.FailDelivery = false; }
        Assert.DoesNotContain(fixture.Logs, line => line.Contains("fail@example.test", StringComparison.Ordinal) || line.Contains("smtp down", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SessionsWithoutEmailCannotRequestCodes()
    {
        var client = Session(Guid.NewGuid(), Guid.NewGuid(), email: null);
        Assert.Equal("MFA_EMAIL_MISSING", await Code(await client.PostAsync("/api/v1/security/mfa/email/send", null)));
    }
}
