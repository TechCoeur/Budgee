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
            if (fixture.FailDelivery)
                throw new System.Net.Mail.SmtpException("smtp down",
                    new IOException("io", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.TimedOut)));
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
        Assert.Contains(fixture.Logs, line => line.Contains("SmtpException, SMTP status GeneralFailure, inner IOException, socket error TimedOut", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SessionsWithoutEmailCannotRequestCodes()
    {
        var client = Session(Guid.NewGuid(), Guid.NewGuid(), email: null);
        Assert.Equal("MFA_EMAIL_MISSING", await Code(await client.PostAsync("/api/v1/security/mfa/email/send", null)));
    }

    private async Task<(HttpClient Client, string Token)> SignedIn(Guid user, string email = "owner@example.test")
    {
        var client = Session(user, Guid.NewGuid(), email);
        var verified = await Verify(client, await SendCode(client, email));
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        return (client, (await verified.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("unlockToken").GetString()!);
    }

    private static HttpClient WithUnlock(HttpClient client, string? token)
    {
        client.DefaultRequestHeaders.Remove(SessionSecurityService.UnlockHeader);
        if (token is not null) client.DefaultRequestHeaders.Add(SessionSecurityService.UnlockHeader, token);
        return client;
    }

    private static async Task<string> Token(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("unlockToken").GetString()!;
    }

    [Theory]
    [InlineData("246810", true)]
    [InlineData("135790", true)]
    [InlineData("111111", false)]
    [InlineData("123456", false)]
    [InlineData("987654", false)]
    [InlineData("12345", false)]
    [InlineData("12a456", false)]
    public void PinRules(string pin, bool valid) => Assert.Equal(valid, SessionSecurityService.ValidPin(pin));

    [Fact]
    public async Task FirstSetupOffersAPinThatThenGuardsEveryRequest()
    {
        var user = Guid.NewGuid();
        var (client, _) = await SignedIn(user, "pin@example.test");
        var status = await client.GetFromJsonAsync<JsonElement>("/api/v1/security/session");
        Assert.True(status.GetProperty("pin").GetProperty("promptPending").GetBoolean());
        Assert.False(status.GetProperty("pin").GetProperty("set").GetBoolean());

        Assert.Equal("PIN_WEAK", await Code(await client.PostAsJsonAsync("/api/v1/security/pin", new { pin = "123456" })));
        var token = await Token(await client.PostAsJsonAsync("/api/v1/security/pin", new { pin = "246810" }));
        status = await WithUnlock(client, token).GetFromJsonAsync<JsonElement>("/api/v1/security/session");
        Assert.False(status.GetProperty("pin").GetProperty("promptPending").GetBoolean());
        Assert.True(status.GetProperty("pin").GetProperty("unlocked").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/me")).StatusCode);

        // Reopening the app (no token in memory) needs the PIN.
        var locked = await WithUnlock(client, null).GetAsync("/api/v1/me");
        Assert.Equal((HttpStatusCode)423, locked.StatusCode);
        Assert.Equal("PIN_REQUIRED", await Code(locked));
        Assert.Equal("PIN_REQUIRED", await Code(await client.PostAsJsonAsync("/api/v1/security/pin", new { pin = "135790" })));
        Assert.Equal("PIN_REQUIRED", await Code(await client.PostAsync("/api/v1/security/pin/remove", null)));
        var wrong = await client.PostAsJsonAsync("/api/v1/security/pin/verify", new { pin = "135790" });
        Assert.Equal("PIN_INVALID", await Code(wrong));
        Assert.Contains("4 tries left", await wrong.Content.ReadAsStringAsync());
        var next = await Token(await client.PostAsJsonAsync("/api/v1/security/pin/verify", new { pin = "246810" }));
        Assert.Equal(HttpStatusCode.NotFound, (await WithUnlock(client, next).GetAsync("/api/v1/me")).StatusCode);
        // An older unlock stops working once the app unlocks again.
        Assert.Equal("PIN_REQUIRED", await Code(await WithUnlock(client, token).GetAsync("/api/v1/me")));

        // Turning the PIN off needs the unlocked app, then no PIN is asked.
        Assert.Equal(HttpStatusCode.NoContent, (await WithUnlock(client, next).PostAsync("/api/v1/security/pin/remove", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await WithUnlock(client, null).GetAsync("/api/v1/me")).StatusCode);
        status = await client.GetFromJsonAsync<JsonElement>("/api/v1/security/session");
        Assert.False(status.GetProperty("pin").GetProperty("promptPending").GetBoolean());
    }

    [Fact]
    public async Task NotNowHidesTheFirstSetupPrompt()
    {
        var (client, _) = await SignedIn(Guid.NewGuid(), "skip@example.test");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/security/pin/skip", null)).StatusCode);
        var status = await client.GetFromJsonAsync<JsonElement>("/api/v1/security/session");
        Assert.False(status.GetProperty("pin").GetProperty("promptPending").GetBoolean());
        Assert.False(status.GetProperty("pin").GetProperty("set").GetBoolean());
    }

    [Fact]
    public async Task FiveWrongPinsSignOutEveryDevice()
    {
        var user = Guid.NewGuid();
        var (phone, token) = await SignedIn(user, "lock@example.test");
        await Token(await phone.PostAsJsonAsync("/api/v1/security/pin", new { pin = "246810" }));
        await fixture.OwnerSql($"UPDATE budgee.mfa_challenges SET \"CreatedAt\" = \"CreatedAt\" - interval '2 minutes' WHERE \"UserId\" = '{user}'");
        var (laptop, laptopToken) = await SignedIn(user, "lock@example.test");
        WithUnlock(phone, null);
        for (var i = 0; i < 4; i++)
            Assert.Equal("PIN_INVALID", await Code(await phone.PostAsJsonAsync("/api/v1/security/pin/verify", new { pin = "135790" })));
        var last = await phone.PostAsJsonAsync("/api/v1/security/pin/verify", new { pin = "135790" });
        Assert.Equal(HttpStatusCode.Unauthorized, last.StatusCode);
        Assert.Equal("SESSION_EXPIRED", await Code(last));
        Assert.Equal("SESSION_EXPIRED", await Code(await phone.GetAsync("/api/v1/security/session")));
        Assert.Equal("SESSION_EXPIRED", await Code(await WithUnlock(laptop, laptopToken).GetAsync("/api/v1/me")));
        // The right PIN does not bring an ended sign-in back.
        Assert.Equal("SESSION_EXPIRED", await Code(await phone.PostAsJsonAsync("/api/v1/security/pin/verify", new { pin = "246810" })));
    }

    [Fact]
    public async Task ForgotPinEndsSignInsAndOffersANewPinAfterTheEmailCode()
    {
        var user = Guid.NewGuid();
        var (client, _) = await SignedIn(user, "forgot@example.test");
        await Token(await client.PostAsJsonAsync("/api/v1/security/pin", new { pin = "246810" }));
        WithUnlock(client, null);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/security/pin/forgot", null)).StatusCode);
        Assert.Equal("SESSION_EXPIRED", await Code(await client.GetAsync("/api/v1/me")));

        await fixture.OwnerSql($"UPDATE budgee.mfa_challenges SET \"CreatedAt\" = \"CreatedAt\" - interval '2 minutes' WHERE \"UserId\" = '{user}'");
        var (again, _) = await SignedIn(user, "forgot@example.test");
        var status = await again.GetFromJsonAsync<JsonElement>("/api/v1/security/session");
        Assert.False(status.GetProperty("pin").GetProperty("set").GetBoolean());
        Assert.True(status.GetProperty("pin").GetProperty("promptPending").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await again.GetAsync("/api/v1/me")).StatusCode);
    }
}
