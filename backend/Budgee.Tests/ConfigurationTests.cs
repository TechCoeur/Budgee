using Microsoft.AspNetCore.Hosting;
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
        using var factory = new StartupValidationFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Supabase:Url"] = url,
                ["ConnectionStrings:Budgee"] = connection,
                ["Smtp:Host"] = "smtp.example.test", ["Smtp:Username"] = "sender", ["Smtp:Password"] = "unused", ["Smtp:From"] = "codes@example.test"
            }));
        });
        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains(exception.Failures, failure => failure.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("http://test.supabase.co", "Host=localhost;Username=budgee_api", "Set Supabase__Url")]
    [InlineData("https://test.supabase.co", "Host=db.example;Username=budgee_api;Password=DO-NOT-PRINT;SSL Mode=Require", "VerifyFull")]
    public void OriginalValidationIsPreservedEvenAfterFailedHostWasDisposed(string url, string connection, string expected)
    {
        using var factory = new StartupValidationFactory(waitForFailedHostDisposal: true).WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Supabase:Url"] = url,
                ["ConnectionStrings:Budgee"] = connection,
                ["Smtp:Host"] = "smtp.example.test", ["Smtp:Username"] = "sender", ["Smtp:Password"] = "unused", ["Smtp:From"] = "codes@example.test"
            }));
        });
        var failure = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains(expected, failure.Message);
        Assert.DoesNotContain("DO-NOT-PRINT", failure.Message);
    }

    [Fact]
    public async Task ValidConfigurationStillStartsNormally()
    {
        using var factory = new StartupValidationFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Supabase:Url"] = "https://test.supabase.co",
                ["ConnectionStrings:Budgee"] = "Host=localhost;Database=unused;Username=budgee_api",
                ["Smtp:Host"] = "smtp.example.test", ["Smtp:Username"] = "sender", ["Smtp:Password"] = "unused", ["Smtp:From"] = "codes@example.test"
            }));
        });
        using var client = factory.CreateClient();
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Theory]
    [InlineData("Testing", null, "", "Login codes need Smtp__Host")]
    [InlineData("Testing", null, "not-an-address", "Login codes need Smtp__Host")]
    [InlineData("Production", "false", "codes@example.test", "Login MFA can only be turned off")]
    public void LoginCodeSettingsAreRequired(string environment, string? mfaRequired, string from, string expected)
    {
        using var factory = new StartupValidationFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Supabase:Url"] = "https://test.supabase.co",
                ["ConnectionStrings:Budgee"] = "Host=localhost;Database=unused;Username=budgee_api",
                ["Security:MfaRequired"] = mfaRequired,
                ["Smtp:Host"] = "smtp.example.test", ["Smtp:Username"] = "sender", ["Smtp:Password"] = "unused", ["Smtp:From"] = from
            }));
        });
        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains(exception.Failures, failure => failure.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("gmail", "", "Login codes by Gmail API need")]
    [InlineData("carrier-pigeon", "token", "Set Mail__Provider to smtp or gmail")]
    public void GmailProviderSettingsAreRequired(string provider, string refreshToken, string expected)
    {
        using var factory = new StartupValidationFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Supabase:Url"] = "https://test.supabase.co",
                ["ConnectionStrings:Budgee"] = "Host=localhost;Database=unused;Username=budgee_api",
                ["Mail:Provider"] = provider,
                ["Smtp:Host"] = "smtp.example.test", ["Smtp:Username"] = "sender", ["Smtp:Password"] = "unused", ["Smtp:From"] = "codes@example.test",
                ["Gmail:ClientId"] = "client", ["Gmail:ClientSecret"] = "secret", ["Gmail:RefreshToken"] = refreshToken, ["Gmail:From"] = "codes@example.test"
            }));
        });
        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains(exception.Failures, failure => failure.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public async Task GmailProviderStartsWithoutSmtpSettings()
    {
        using var factory = new StartupValidationFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Supabase:Url"] = "https://test.supabase.co",
                ["ConnectionStrings:Budgee"] = "Host=localhost;Database=unused;Username=budgee_api",
                ["Mail:Provider"] = "gmail",
                ["Gmail:ClientId"] = "client", ["Gmail:ClientSecret"] = "secret", ["Gmail:RefreshToken"] = "token", ["Gmail:From"] = "codes@example.test"
            }));
        });
        using var client = factory.CreateClient();
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.IsType<Budgee.Api.Security.GmailLoginCodeSender>(factory.Services.GetService(typeof(Budgee.Api.Security.ILoginCodeSender)));
    }
}
