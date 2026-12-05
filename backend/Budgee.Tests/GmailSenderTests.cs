using System.Net;
using System.Text;
using System.Text.Json;
using Budgee.Api.Security;
using Microsoft.Extensions.Options;

namespace Budgee.Tests;

public sealed class GmailSenderTests
{
    private sealed class FakeGoogle : HttpMessageHandler
    {
        public List<(string Url, string? Auth, string Body)> Requests { get; } = [];
        public HttpStatusCode SendStatus { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            if (request.RequestUri!.Host == "oauth2.googleapis.com")
                return new HttpResponseMessage(TokenStatus)
                {
                    Content = new StringContent(TokenStatus == HttpStatusCode.OK
                        ? $"{{\"access_token\":\"access-{Requests.Count}\",\"expires_in\":3599}}" : "{\"error\":\"invalid_grant\",\"secret\":\"DO-NOT-LOG\"}")
                };
            return new HttpResponseMessage(SendStatus) { Content = new StringContent("{\"id\":\"m1\"}") };
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly GmailSettings Settings = new()
    {
        ClientId = "client", ClientSecret = "secret", RefreshToken = "refresh", From = "codes@example.test"
    };

    [Fact]
    public async Task SendsTheCodeAsARawMessageAndReusesTheAccessToken()
    {
        var google = new FakeGoogle();
        var clock = new Clock();
        var sender = new GmailLoginCodeSender(Options.Create(Settings), new Factory(google), clock);
        await sender.Send("owner@example.test", "123456", TimeSpan.FromMinutes(10), default);

        Assert.Equal("https://oauth2.googleapis.com/token", google.Requests[0].Url);
        Assert.Contains("grant_type=refresh_token", google.Requests[0].Body);
        Assert.Contains("refresh_token=refresh", google.Requests[0].Body);
        Assert.Equal("https://gmail.googleapis.com/gmail/v1/users/me/messages/send", google.Requests[1].Url);
        Assert.Equal("Bearer access-1", google.Requests[1].Auth);
        var raw = JsonDocument.Parse(google.Requests[1].Body).RootElement.GetProperty("raw").GetString()!;
        Assert.DoesNotContain('+', raw);
        Assert.DoesNotContain('/', raw);
        var mime = Encoding.UTF8.GetString(Convert.FromBase64String(raw.Replace('-', '+').Replace('_', '/').PadRight((raw.Length + 3) / 4 * 4, '=')));
        Assert.Contains("From: =?UTF-8?B?QnVkZ2Vl?= <codes@example.test>\r\n", mime);
        Assert.Contains("To: <owner@example.test>\r\n", mime);
        Assert.Contains("Content-Type: multipart/alternative;", mime);
        var parts = EmailTemplateTests.DecodeTextParts(mime);
        Assert.Equal(2, parts.Count);
        Assert.Contains("Your Budgee sign-in code is 123456", parts[0]);
        Assert.Contains("expires in 10 minutes", parts[0]);
        Assert.Contains("123456", parts[1]);
        Assert.Contains("cid:budgee-symbol", parts[1]);
        Assert.Contains("Content-ID: <budgee-symbol>", mime);
        Assert.Contains("Content-ID: <techcoeur-logo>", mime);

        // The access token is cached until shortly before it expires.
        await sender.Send("owner@example.test", "654321", TimeSpan.FromMinutes(10), default);
        Assert.Equal(3, google.Requests.Count);
        clock.Now = clock.Now.AddMinutes(59);
        await sender.Send("owner@example.test", "111222", TimeSpan.FromMinutes(10), default);
        Assert.Equal(5, google.Requests.Count);
        Assert.Equal("Bearer access-4", google.Requests[4].Auth);
    }

    [Fact]
    public async Task RefusalsReportOnlyTheStepAndStatus()
    {
        var google = new FakeGoogle { TokenStatus = HttpStatusCode.BadRequest };
        var sender = new GmailLoginCodeSender(Options.Create(Settings), new Factory(google), new Clock());
        var token = await Assert.ThrowsAsync<GmailApiException>(() => sender.Send("owner@example.test", "123456", TimeSpan.FromMinutes(10), default));
        Assert.Equal(("token", 400), (token.Step, token.Status));
        Assert.DoesNotContain("DO-NOT-LOG", token.Message);

        google.TokenStatus = HttpStatusCode.OK;
        google.SendStatus = HttpStatusCode.Forbidden;
        var send = await Assert.ThrowsAsync<GmailApiException>(() => sender.Send("owner@example.test", "123456", TimeSpan.FromMinutes(10), default));
        Assert.Equal(("send", 403), (send.Step, send.Status));
    }

    [Theory]
    [InlineData("owner@example.test\r\nBcc: x@example.test")]
    [InlineData("a>b@example.test")]
    public void HeaderInjectionIsRefused(string to) =>
        Assert.Throws<ArgumentException>(() => GmailLoginCodeSender.Mime(Settings, to, "123456", TimeSpan.FromMinutes(10)));
}
