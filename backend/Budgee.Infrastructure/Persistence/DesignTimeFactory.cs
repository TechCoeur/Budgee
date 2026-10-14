using Budgee.Application.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
namespace Budgee.Infrastructure.Persistence;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<BudgeeDbContext>
{
    public BudgeeDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("BUDGEE_MIGRATION_CONNECTION") ?? "Host=localhost;Database=budgee;Username=budgee_migrator";
        DatabaseConnectionPolicy.ValidateMigrationConnection(connection);
        return new(new DbContextOptionsBuilder<BudgeeDbContext>().UseNpgsql(connection).Options, new DesignUser());
    }
    private sealed class DesignUser : ICurrentUser { public Guid Id => Guid.Empty; }
}
