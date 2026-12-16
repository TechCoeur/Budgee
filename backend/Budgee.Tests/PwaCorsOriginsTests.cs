using Budgee.Api.Security;

namespace Budgee.Tests;

public sealed class PwaCorsOriginsTests
{
    [Fact]
    public void WithoutExtraOriginsOnlyProductionOriginsAreAllowed()
    {
        Assert.Equal(PwaCorsOrigins.Production, PwaCorsOrigins.Resolve(null));
        Assert.Equal(PwaCorsOrigins.Production, PwaCorsOrigins.Resolve("  "));
    }

    [Fact]
    public void StagingOriginsAreAddedOnceAndNormalized()
    {
        var origins = PwaCorsOrigins.Resolve("https://develop.budgee-1be.pages.dev/; https://staging.example.com,https://budgeeapp.techcoeur.com");
        Assert.Equal(
            [.. PwaCorsOrigins.Production, "https://develop.budgee-1be.pages.dev", "https://staging.example.com"],
            origins);
    }

    [Theory]
    [InlineData("http://develop.budgee-1be.pages.dev")]
    [InlineData("https://*.pages.dev")]
    [InlineData("https://develop.budgee-1be.pages.dev/app")]
    [InlineData("https://develop.budgee-1be.pages.dev?x=1")]
    [InlineData("https://user@develop.budgee-1be.pages.dev")]
    [InlineData("develop.budgee-1be.pages.dev")]
    public void UnsafeOriginsStopStartup(string value) =>
        Assert.Throws<InvalidOperationException>(() => PwaCorsOrigins.Resolve(value));
}
