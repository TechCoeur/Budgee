using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
using Microsoft.EntityFrameworkCore;
namespace Budgee.Infrastructure.Persistence;

public sealed class BudgeeDbContext(DbContextOptions<BudgeeDbContext> options, ICurrentUser user) : DbContext(options)
{
    public Guid UserId => user.Id;
    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        options.UseNpgsql(npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "budgee"));
        options.AddInterceptors(new UserConnectionInterceptor(user));
    }
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema("budgee");
        Owned<Wallet>(b, "wallets"); Owned<IncomeEvent>(b, "income_events"); Owned<Debt>(b, "debts");
        Owned<Obligation>(b, "obligations"); Owned<Payment>(b, "payments"); Owned<AuditEvent>(b, "audit_events"); Owned<MutationReceipt>(b, "mutation_receipts");
        b.Entity<Wallet>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<Wallet>().Property(x => x.Currency).HasMaxLength(3);
        b.Entity<Wallet>().Property(x => x.Timezone).HasMaxLength(64);
        b.Entity<Wallet>().ToTable(t => t.HasCheckConstraint("wallet_amounts", "\"AvailableMinor\" >= 0 AND \"BufferMinor\" >= 0 AND \"PlannedSavingsMinor\" >= 0"));
        b.Entity<Debt>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<Debt>().ToTable(t => t.HasCheckConstraint("debt_amounts", "\"BalanceMinor\" >= 0 AND \"MinimumMinor\" > 0 AND \"AnnualRateBps\" >= 0"));
        b.Entity<IncomeEvent>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<IncomeEvent>().HasIndex(x => new { x.UserId, x.SourceId, x.ExpectedOn }).IsUnique();
        b.Entity<IncomeEvent>().ToTable(t =>
        {
            t.HasCheckConstraint("income_amount", "\"AmountMinor\" > 0");
            t.HasCheckConstraint("income_actual_amount", "\"ActualAmountMinor\" IS NULL OR \"ActualAmountMinor\" > 0");
            t.HasCheckConstraint("income_receipt_facts", "\"ConfirmedAt\" IS NULL OR \"ActualAmountMinor\" IS NOT NULL");
        });
        b.Entity<Obligation>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<Obligation>().Ignore(x => x.RemainingMinor);
        b.Entity<Obligation>().HasIndex(x => new { x.UserId, x.SeriesId, x.DueOn }).IsUnique();
        b.Entity<Obligation>().HasOne<Debt>().WithMany().HasForeignKey(x => new { x.UserId, x.DebtId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Obligation>().ToTable(t => t.HasCheckConstraint("obligation_amounts", "\"AmountMinor\" > 0 AND \"PaidMinor\" >= 0 AND \"PaidMinor\" <= \"AmountMinor\" AND \"ReservedMinor\" >= 0 AND \"ReservedMinor\" <= \"AmountMinor\" - \"PaidMinor\""));
        b.Entity<Payment>().HasOne<Obligation>().WithMany().HasForeignKey(x => new { x.UserId, x.ObligationId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Payment>().ToTable(t => t.HasCheckConstraint("payment_amount", "\"AmountMinor\" > 0"));
        b.Entity<AuditEvent>().Property(x => x.Action).HasMaxLength(64);
        b.Entity<AuditEvent>().Property(x => x.Reason).HasMaxLength(300);
        b.Entity<AuditEvent>().Property(x => x.DataJson).HasColumnType("jsonb");
        b.Entity<MutationReceipt>().HasIndex(x => new { x.UserId, x.Key }).IsUnique();
        b.Entity<MutationReceipt>().Property(x => x.Fingerprint).HasMaxLength(64);
    }
    private void Owned<T>(ModelBuilder b, string table) where T : OwnedRecord
    {
        b.Entity<T>().ToTable(table); b.Entity<T>().HasKey(x => x.Id);
        b.Entity<T>().HasAlternateKey(x => new { x.UserId, x.Id });
        b.Entity<T>().HasQueryFilter(x => x.UserId == UserId);
        b.Entity<T>().HasIndex(x => x.UserId);
    }
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateChanges();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        ValidateChanges();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }
    private void ValidateChanges()
    {
        foreach (var entry in ChangeTracker.Entries<OwnedRecord>().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            Rules.Require(UserId != Guid.Empty && entry.Entity.UserId == UserId, "FORBIDDEN", "Record ownership mismatch.", 403);
            if (entry.State != EntityState.Added)
                Rules.Require(entry.Property(x => x.UserId).OriginalValue == UserId, "FORBIDDEN", "Record ownership cannot change.", 403);
            if (entry.Entity is Payment or AuditEvent or MutationReceipt)
                Rules.Require(entry.State == EntityState.Added, "IMMUTABLE_RECORD", "Financial confirmations and audit records are immutable.", 409);
        }
    }
}
