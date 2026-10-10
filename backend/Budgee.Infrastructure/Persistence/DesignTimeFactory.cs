using Budgee.Application.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
namespace Budgee.Infrastructure.Persistence;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<BudgeeDbContext>
{
    public BudgeeDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<BudgeeDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("BUDGEE_MIGRATION_CONNECTION") ?? "Host=localhost;Database=budgee;Username=budgee_migrator")
        .Options, new DesignUser());
    private sealed class DesignUser : ICurrentUser { public Guid Id => Guid.Empty; }
}
