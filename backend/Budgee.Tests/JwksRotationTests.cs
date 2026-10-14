using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Budgee.Api.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Budgee.Tests;

public sealed class JwksRotationTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private const string Issuer = "https://test.supabase.co/auth/v1";
    private sealed class Documents(string json) : IDocumentRetriever
    {
        public string Json = json;
        public int Calls;
        public Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            Assert.Equal(Issuer + "/.well-known/jwks.json", address);
            Interlocked.Increment(ref Calls); return Task.FromResult(Json);
        }
    }
    private static string Jwks(params RsaSecurityKey[] keys) => JsonSerializer.Serialize(new { keys = keys.Select(k =>
    {
        var parameters = k.Rsa.ExportParameters(false);
        return new { kty = "RSA", kid = k.KeyId, use = "sig", alg = "RS256", n = Base64UrlEncoder.Encode(parameters.Modulus!), e = Base64UrlEncoder.Encode(parameters.Exponent!) };
    }) });
    private static string Token(RsaSecurityKey key, Guid user, bool expired = false)
    {
        var now = DateTime.UtcNow;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(Issuer, "authenticated",
            [new Claim("sub", user.ToString()), new Claim("role", "authenticated"), new Claim("is_anonymous", "false", ClaimValueTypes.Boolean), new Claim("session_id", Guid.NewGuid().ToString())],
            now.AddHours(-2), expired ? now.AddHours(-1) : now.AddMinutes(10), new SigningCredentials(key, SecurityAlgorithms.RsaSha256)));
    }

    [Fact]
    public async Task ProductionRetrieverCachesAndRefreshesOverlappingKeysThroughBearerHandler()
    {
        using var oldRsa = RSA.Create(2048); using var newRsa = RSA.Create(2048);
        var oldKey = new RsaSecurityKey(oldRsa) { KeyId = "old" }; var newKey = new RsaSecurityKey(newRsa) { KeyId = "new" };
        var documents = new Documents(Jwks(oldKey));
        var manager = new ConfigurationManager<OpenIdConnectConfiguration>(Issuer + "/.well-known/jwks.json", new SupabaseJwksRetriever(Issuer), documents);
        using var app = fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options => options.ConfigurationManager = manager)));
        using var client = app.CreateClient(); var user = Guid.NewGuid();
        async Task<HttpStatusCode> Read(string token)
        {
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            return (await client.GetAsync("/api/v1/me")).StatusCode;
        }
        var oldToken = Token(oldKey, user);
        Assert.Equal(HttpStatusCode.NotFound, await Read(oldToken));
        Assert.Equal(HttpStatusCode.NotFound, await Read(oldToken)); Assert.Equal(1, documents.Calls);
        documents.Json = Jwks(oldKey, newKey);
        // Unknown kid drives the real JwtBearer refresh; initial rejection is allowed during refresh.
        var newToken = Token(newKey, user); var result = await Read(newToken);
        for (var attempt = 0; attempt < 100 && result == HttpStatusCode.Unauthorized; attempt++)
        {
            await Task.Delay(50); result = await Read(newToken);
        }
        Assert.Equal(HttpStatusCode.NotFound, result);
        Assert.True(documents.Calls >= 2);
        Assert.Equal(HttpStatusCode.NotFound, await Read(oldToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await Read(Token(newKey, user, expired: true)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Read(oldToken[..^10] + "AAAAAAAAAA"));
    }
}
