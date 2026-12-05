using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Budgee.Api.Security;

/// <summary>
/// Gmail API settings for the Google Workspace sender mailbox. The refresh token comes from a
/// one-time OAuth consent by that mailbox for the gmail.send scope only.
/// </summary>
public sealed class GmailSettings
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string From { get; set; } = "";
    public string FromName { get; set; } = "Budgee";
    public bool Complete => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret) &&
        !string.IsNullOrWhiteSpace(RefreshToken) && MailAddress.TryCreate(From, out _);
}

/// <summary>Thrown when Google refuses a request. Carries only the HTTP status, never the response body.</summary>
public sealed class GmailApiException(string step, int status) : Exception($"Gmail API {step} failed with HTTP {status}.")
{
    public string Step { get; } = step;
    public int Status { get; } = status;
}

/// <summary>
/// Sends login codes over HTTPS (port 443) through the Gmail API, for hosts such as Render's free
/// plan that block outbound SMTP ports.
/// </summary>
public sealed class GmailLoginCodeSender(IOptions<GmailSettings> options, IHttpClientFactory clients, TimeProvider clock) : ILoginCodeSender
{
    public const string ClientName = "gmail-api";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";
    private const string SendUrl = "https://gmail.googleapis.com/gmail/v1/users/me/messages/send";
    private readonly SemaphoreSlim tokenLock = new(1, 1);
    private string? accessToken;
    private DateTimeOffset accessTokenExpires;

    public async Task Send(string email, string code, TimeSpan validFor, CancellationToken ct)
    {
        var settings = options.Value;
        var raw = Base64Url(Encoding.UTF8.GetBytes(Mime(settings, email, code, validFor)));
        var token = await AccessToken(settings, ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, SendUrl) { Content = JsonContent.Create(new { raw }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) Forget();
        if (!response.IsSuccessStatusCode) throw new GmailApiException("send", (int)response.StatusCode);
    }

    private void Forget() { accessToken = null; accessTokenExpires = default; }

    private async Task<string> AccessToken(GmailSettings settings, CancellationToken ct)
    {
        await tokenLock.WaitAsync(ct);
        try
        {
            if (accessToken is not null && clock.GetUtcNow() < accessTokenExpires) return accessToken;
            using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = settings.ClientId,
                    ["client_secret"] = settings.ClientSecret,
                    ["refresh_token"] = settings.RefreshToken,
                    ["grant_type"] = "refresh_token"
                })
            };
            using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) throw new GmailApiException("token", (int)response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
            var token = body.RootElement.GetProperty("access_token").GetString()
                ?? throw new GmailApiException("token", (int)response.StatusCode);
            var seconds = body.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            accessToken = token;
            accessTokenExpires = clock.GetUtcNow().AddSeconds(Math.Max(0, seconds - 120));
            return token;
        }
        finally { tokenLock.Release(); }
    }

    public static string Mime(GmailSettings settings, string email, string code, TimeSpan validFor)
    {
        Rules(settings.From); Rules(email);
        var body = LoginCodeEmail.Body(code, validFor);
        return string.Join("\r\n",
            $"From: {EncodedWord(settings.FromName)} <{settings.From}>",
            $"To: <{email}>",
            $"Subject: {EncodedWord(LoginCodeEmail.Subject)}",
            "MIME-Version: 1.0",
            "Content-Type: text/plain; charset=UTF-8",
            "Content-Transfer-Encoding: base64",
            "",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(body), Base64FormattingOptions.InsertLineBreaks));
    }

    // Header injection guard: addresses never contain line breaks or angle brackets.
    private static void Rules(string address)
    {
        if (address.IndexOfAny(['\r', '\n', '<', '>']) >= 0 || !MailAddress.TryCreate(address, out _))
            throw new ArgumentException("Invalid email address.");
    }

    private static string EncodedWord(string text) =>
        "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text.Replace("\r", "").Replace("\n", ""))) + "?=";

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public static class LoginCodeEmail
{
    public const string Subject = "Your Budgee sign-in code";
    public static string Body(string code, TimeSpan validFor) => $"""
        Your Budgee sign-in code is {code}

        It expires in {(int)validFor.TotalMinutes} minutes and works once.

        If you did not just sign in to Budgee, someone may know your password. Change it from the Budgee sign-in screen.
        """;
}
