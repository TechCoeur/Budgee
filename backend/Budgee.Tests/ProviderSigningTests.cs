using System.Net;
using System.Net.Http.Json;
using Microsoft.IdentityModel.Tokens;

namespace Budgee.Tests;

public sealed class ProviderSigningTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Es256RegisteredSessionCanCreateAndReadItsOwnWallet()
    {
        using var client = fixture.Client(Guid.NewGuid(), signingAlgorithm: SecurityAlgorithms.EcdsaSha256);
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var result = await client.PostAsJsonAsync("/api/v1/me", new { availableMinor = 12345L, bufferMinor = 0L, plannedSavingsMinor = 0L });
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var wallet = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/me");
        Assert.Equal(12345, wallet.GetProperty("availableMinor").GetInt64());
    }

    [Fact]
    public async Task LegacyHmacSigningCannotReadFinancialData()
    {
        using var client = fixture.Client(Guid.NewGuid(), signingAlgorithm: SecurityAlgorithms.HmacSha256);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }
}
