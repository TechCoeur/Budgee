using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Budgee.Tests;

public sealed class ConfigurationTests
{
    [Theory]
    [InlineData("", "Host=localhost;Database=unused;Username=budgee_api", "Set Supabase__Url")]
    [InlineData("http://test.supabase.co", "Host=localhost;Database=unused;Username=budgee_api", "Set Supabase__Url")]
    [InlineData("https://user:PRIVATE@test.supabase.co", "Host=localhost;Database=unused;Username=budgee_api", "Set Supabase__Url")]
    [InlineData("https://test.supabase.co/#fragment", "Host=localhost;Database=unused;Username=budgee_api", "Set Supabase__Url")]
    [InlineData("https://test.supabase.co", "", "Set ConnectionStrings__Budgee")]
    public void MissingOrInsecureConfigurationFailsStartup(string url, string connection, string expected)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Supabase:Url"] = url,
                ["ConnectionStrings:Budgee"] = connection
            }));
        });
        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains(exception.Failures, failure => failure.Contains(expected, StringComparison.Ordinal));
    }
}
