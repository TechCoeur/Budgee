using Budgee.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Budgee.Tests;

public sealed class DatabaseConnectionPolicyTests
{
    [Theory]
    [InlineData("Host=db.example;Username=budgee_deletion_worker;SSL Mode=VerifyFull", true)]
    [InlineData("Host=pooler.example;Username=budgee_deletion_worker.project;SSL Mode=VerifyFull", true)]
    [InlineData("Host=db.example;Username=budgee_api;SSL Mode=VerifyFull", false)]
    [InlineData("Host=db.example;Username=postgres;SSL Mode=VerifyFull", false)]
    [InlineData("Host=db.example;Username=budgee_deletion_worker;SSL Mode=Require", false)]
    [InlineData("Host=db.example;Username=budgee_deletion_worker;Port=6543;SSL Mode=VerifyFull", false)]
    public void DeletionWorkerRequiresDedicatedRoleAndVerifiedTransport(string connection, bool expected) =>
        Assert.Equal(expected, DatabaseConnectionPolicy.IsDeletionWorkerConnectionSafe(connection));

    [Theory]
    [InlineData("Host=db.example;Username=budgee_api;SSL Mode=VerifyFull", true)]
    [InlineData("Host=pooler.example;Username=budgee_api.project;Port=5432;SSL Mode=VerifyFull", true)]
    [InlineData("Host=localhost;Username=budgee_api", true)]
    [InlineData("Host=db.example;Username=budgee_api;SSL Mode=Require", false)]
    [InlineData("Host=db.example;Username=budgee_api;SSL Mode=VerifyCA", false)]
    [InlineData("Host=db.example;Username=budgee_api", false)]
    [InlineData("Host=db.example;Username=postgres;SSL Mode=VerifyFull", false)]
    [InlineData("Host=db.example;Username=service_role;SSL Mode=VerifyFull", false)]
    [InlineData("Host=pooler.example;Username=budgee_api.project;Port=6543;SSL Mode=VerifyFull", false)]
    [InlineData("Host=db.example;Username=budgee_api;SSL Mode=VerifyFull;No Reset On Close=true", false)]
    [InlineData("Host=db.example;Username=budgee_api;SSL Mode=VerifyFull;Multiplexing=true", false)]
    [InlineData("Password=DO-NOT-PRINT;UnknownSetting=true", false)]
    public void RuntimePolicyRejectsUnsafeTransportAndOwnerConnections(string connection, bool expected) =>
        Assert.Equal(expected, DatabaseConnectionPolicy.IsRuntimeConnectionSafe(connection));

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void RemoteDevelopmentAndProductionRejectUnverifiedTlsWithoutExposingSecrets(string environment)
    {
        using var factory = new StartupValidationFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Supabase:Url"] = "https://test.supabase.co",
                ["ConnectionStrings:Budgee"] = "Host=db.example;Username=budgee_api;Password=DO-NOT-PRINT;SSL Mode=Require",
                ["Smtp:Host"] = "smtp.example.test", ["Smtp:Username"] = "sender", ["Smtp:Password"] = "unused", ["Smtp:From"] = "codes@example.test"
            }));
        });
        var failure = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains("VerifyFull", failure.Message);
        Assert.DoesNotContain("DO-NOT-PRINT", failure.Message);
    }

    [Fact]
    public void MigrationTransportAlsoRequiresVerifiedTlsAndSanitizesFailure()
    {
        DatabaseConnectionPolicy.ValidateMigrationConnection("Host=db.example;Username=postgres;SSL Mode=VerifyFull");
        var failure = Assert.Throws<InvalidOperationException>(() => DatabaseConnectionPolicy.ValidateMigrationConnection(
            "Host=db.example;Username=postgres;Password=DO-NOT-PRINT;SSL Mode=Require"));
        Assert.DoesNotContain("DO-NOT-PRINT", failure.Message);
    }
}
