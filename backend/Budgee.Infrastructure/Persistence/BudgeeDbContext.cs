using Budgee.Application.Shared;
using Budgee.Domain.Ai;
using Budgee.Domain.Audit;
using Budgee.Domain.Cards;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
using Budgee.Domain.Savings;
using Budgee.Domain.Planning;
using Budgee.Domain.Reports;
using Budgee.Domain.Reminders;
using Budgee.Domain.Milestones;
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
        Owned<DebtBalanceCorrection>(b, "debt_balance_corrections");
        Owned<Obligation>(b, "obligations"); Owned<Payment>(b, "payments"); Owned<PaymentCorrection>(b, "payment_corrections"); Owned<AuditEvent>(b, "audit_events"); Owned<MutationReceipt>(b, "mutation_receipts");
        Owned<SavingsGoal>(b, "savings_goals"); Owned<SavingsContribution>(b, "savings_contributions");
        Owned<WeeklyReport>(b, "weekly_reports");
        b.Entity<WeeklyReport>().HasIndex(x => new { x.UserId, x.WeekStart }).IsUnique();
        b.Entity<WeeklyReport>().Property(x => x.Timezone).HasMaxLength(64);
        b.Entity<WeeklyReport>().Property(x => x.DetailJson).HasColumnType("jsonb");
        Owned<ReminderSettings>(b, "reminder_settings");
        b.Entity<ReminderSettings>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<ReminderSettings>().ToTable(t => t.HasCheckConstraint("reminder_lead_days", "\"LeadDays\" BETWEEN 0 AND 7"));
        Owned<InAppNotice>(b, "in_app_notices");
        b.Entity<InAppNotice>().HasIndex(x => new { x.UserId, x.DedupKey }).IsUnique();
        b.Entity<InAppNotice>().Property(x => x.DedupKey).HasMaxLength(120);
        Owned<MilestoneSettings>(b, "milestone_settings");
        b.Entity<MilestoneSettings>().HasIndex(x => x.UserId).IsUnique();
        Owned<Milestone>(b, "milestones");
        b.Entity<Milestone>().HasIndex(x => new { x.UserId, x.DedupKey }).IsUnique();
        b.Entity<Milestone>().Property(x => x.DedupKey).HasMaxLength(120);
        b.Entity<Milestone>().Property(x => x.Code).HasMaxLength(40);
        Owned<Card>(b, "cards"); Owned<CardEntry>(b, "card_entries"); Owned<CardEntryAttachment>(b, "card_entry_attachments");
        b.Entity<Card>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<Card>().Property(x => x.Institution).HasMaxLength(100);
        b.Entity<Card>().Property(x => x.LastFour).HasMaxLength(4);
        b.Entity<Card>().HasOne<Debt>().WithMany().HasForeignKey(x => new { x.UserId, x.DebtId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Card>().HasIndex(x => new { x.UserId, x.DebtId }).IsUnique();
        b.Entity<Card>().ToTable(t => t.HasCheckConstraint("card_guardrails", "\"CapMinor\" > 0 AND (\"CreditLimitMinor\" IS NULL OR \"CreditLimitMinor\" > 0) AND \"WarningPercent\" BETWEEN 1 AND 99 AND (\"CutoffDay\" IS NULL OR \"CutoffDay\" BETWEEN 1 AND 31) AND (\"DueDay\" IS NULL OR \"DueDay\" BETWEEN 1 AND 31)"));
        b.Entity<CardEntry>().HasOne<Card>().WithMany().HasForeignKey(x => new { x.UserId, x.CardId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<CardEntry>().HasOne<CardEntry>().WithMany().HasForeignKey(x => new { x.UserId, x.OriginalEntryId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<CardEntry>().HasOne<Payment>().WithMany().HasForeignKey(x => new { x.UserId, x.PaymentId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<CardEntry>().HasIndex(x => new { x.UserId, x.PaymentId }).IsUnique();
        b.Entity<CardEntry>().HasIndex(x => new { x.UserId, x.CardId, x.ActualOn });
        b.Entity<CardEntry>().Property(x => x.Note).HasMaxLength(300);
        b.Entity<CardEntry>().Property(x => x.Merchant).HasMaxLength(100);
        b.Entity<CardEntry>().Property(x => x.ItemReference).HasMaxLength(100);
        b.Entity<CardEntry>().ToTable(t => t.HasCheckConstraint("card_entry_amount", "\"AmountMinor\" > 0"));
        b.Entity<CardEntryAttachment>().HasOne<CardEntry>().WithMany().HasForeignKey(x => new { x.UserId, x.CardEntryId })
            .HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        b.Entity<CardEntryAttachment>().HasIndex(x => new { x.UserId, x.CardEntryId }).IsUnique();
        b.Entity<CardEntryAttachment>().Property(x => x.FileName).HasMaxLength(100);
        b.Entity<CardEntryAttachment>().Property(x => x.ContentType).HasMaxLength(20);
        b.Entity<CardEntryAttachment>().ToTable(t => t.HasCheckConstraint("card_slip_size", "octet_length(\"Data\") BETWEEN 1 AND 2000000"));
        b.Entity<SavingsGoal>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<SavingsGoal>().ToTable(t => t.HasCheckConstraint("savings_goal_amounts", "\"TargetMinor\" > 0 AND \"PlannedMinor\" >= 0 AND \"PlannedMinor\" <= \"TargetMinor\""));
        b.Entity<SavingsContribution>().HasOne<SavingsGoal>().WithMany().HasForeignKey(x => new { x.UserId, x.GoalId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SavingsContribution>().HasOne<SavingsContribution>().WithMany().HasForeignKey(x => new { x.UserId, x.OriginalContributionId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SavingsContribution>().Property(x => x.Reason).HasMaxLength(300);
        b.Entity<SavingsContribution>().ToTable(t => t.HasCheckConstraint("savings_contribution_amounts", "\"AmountMinor\" <> 0 AND \"PlannedConsumedMinor\" >= 0 AND \"PlannedConsumedMinor\" <= abs(\"AmountMinor\")"));
        b.Entity<Wallet>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<Wallet>().Property(x => x.Currency).HasMaxLength(3);
        b.Entity<Wallet>().Property(x => x.Timezone).HasMaxLength(64);
        b.Entity<Wallet>().ToTable(t => t.HasCheckConstraint("wallet_amounts", "\"AvailableMinor\" >= -1000000000000 AND \"AvailableMinor\" <= 1000000000000 AND \"BufferMinor\" >= 0 AND \"PlannedSavingsMinor\" >= 0"));
        b.Entity<Debt>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<Debt>().Property(x => x.Type).HasMaxLength(100);
        b.Entity<Debt>().Property(x => x.EndFeeLabel).HasMaxLength(40);
        b.Entity<Debt>().ToTable(t => t.HasCheckConstraint("debt_end_of_term", "\"EndFeeMinor\" IS NULL OR (\"EndFeeMinor\" > 0 AND \"EndsOn\" IS NOT NULL)"));
        b.Entity<Debt>().ToTable(t => t.HasCheckConstraint("debt_amounts", "\"BalanceMinor\" >= 0 AND (\"MinimumMinor\" > 0 OR \"Type\" = 'CreditCard' AND \"MinimumMinor\" = 0) AND (\"AnnualRateBps\" IS NULL OR \"AnnualRateBps\" >= 0)"));
        b.Entity<DebtBalanceCorrection>().HasOne<Debt>().WithMany().HasForeignKey(x => new { x.UserId, x.DebtId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DebtBalanceCorrection>().Property(x => x.Reason).HasMaxLength(100);
        b.Entity<DebtBalanceCorrection>().ToTable(t => t.HasCheckConstraint("debt_balance_correction_amounts", "\"PreviousBalanceMinor\" >= 0 AND \"NewBalanceMinor\" >= 0"));
        b.Entity<IncomeEvent>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<IncomeEvent>().HasIndex(x => new { x.UserId, x.SourceId, x.ExpectedOn }).IsUnique();
        b.Entity<IncomeEvent>().ToTable(t =>
        {
            t.HasCheckConstraint("income_amount", "\"AmountMinor\" > 0");
            t.HasCheckConstraint("income_actual_amount", "\"ActualAmountMinor\" IS NULL OR \"ActualAmountMinor\" > 0");
            t.HasCheckConstraint("income_receipt_facts", "\"ConfirmedAt\" IS NULL OR \"ActualAmountMinor\" IS NOT NULL");
        });
        b.Entity<Obligation>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<Obligation>().Property(x => x.Category).HasMaxLength(100);
        b.Entity<Obligation>().Ignore(x => x.RemainingMinor);
        b.Entity<Obligation>().Ignore(x => x.ActualVarianceMinor);
        b.Entity<Obligation>().HasIndex(x => new { x.UserId, x.SeriesId, x.DueOn }).IsUnique();
        b.Entity<Obligation>().HasOne<Debt>().WithMany().HasForeignKey(x => new { x.UserId, x.DebtId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Obligation>().ToTable(t => t.HasCheckConstraint("obligation_amounts", "\"AmountMinor\" > 0 AND \"PaidMinor\" >= 0 AND \"PaidMinor\" <= \"AmountMinor\" AND \"ReservedMinor\" >= 0 AND \"ReservedMinor\" <= \"AmountMinor\" - \"PaidMinor\""));
        b.Entity<Payment>().HasOne<Obligation>().WithMany().HasForeignKey(x => new { x.UserId, x.ObligationId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Payment>().Property(x => x.Reason).HasMaxLength(200);
        b.Entity<Payment>().Property(x => x.Reference).HasMaxLength(100);
        Owned<PaymentReceipt>(b, "payment_receipts");
        b.Entity<PaymentReceipt>().HasOne<Payment>().WithMany().HasForeignKey(x => new { x.UserId, x.PaymentId })
            .HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        b.Entity<PaymentReceipt>().HasIndex(x => new { x.UserId, x.PaymentId }).IsUnique();
        b.Entity<PaymentReceipt>().Property(x => x.FileName).HasMaxLength(100);
        b.Entity<PaymentReceipt>().Property(x => x.ContentType).HasMaxLength(20);
        b.Entity<PaymentReceipt>().ToTable(t => t.HasCheckConstraint("payment_receipt_size", "octet_length(\"Data\") BETWEEN 1 AND 2000000"));
        b.Entity<PaymentCorrection>().HasOne<Payment>().WithMany().HasForeignKey(x => new { x.UserId, x.OriginalPaymentId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PaymentCorrection>().HasIndex(x => new { x.UserId, x.OriginalPaymentId });
        b.Entity<PaymentCorrection>().Property(x => x.Reason).HasMaxLength(100);
        b.Entity<PaymentCorrection>().ToTable(t => t.HasCheckConstraint("payment_correction_amounts", "\"AmountMinor\" > 0 AND (\"PrincipalMinor\" IS NULL OR (\"PrincipalMinor\" >= 0 AND \"PrincipalMinor\" <= \"AmountMinor\"))"));
        b.Entity<Payment>().ToTable(t => t.HasCheckConstraint("payment_amount", "\"AmountMinor\" > 0"));
        b.Entity<Payment>().ToTable(t => t.HasCheckConstraint("payment_allocation", "(\"PrincipalMinor\" IS NULL OR \"PrincipalMinor\" >= 0) AND (\"InterestMinor\" IS NULL OR \"InterestMinor\" >= 0) AND (\"FeesMinor\" IS NULL OR \"FeesMinor\" >= 0)"));
        b.Entity<AuditEvent>().Property(x => x.Action).HasMaxLength(64);
        b.Entity<AuditEvent>().Property(x => x.Reason).HasMaxLength(300);
        b.Entity<AuditEvent>().Property(x => x.DataJson).HasColumnType("jsonb");
        Owned<PlannedPayment>(b, "planned_payments");
        b.Entity<PlannedPayment>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<PlannedPayment>().HasOne<Debt>().WithMany().HasForeignKey(x => new { x.UserId, x.DebtId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PlannedPayment>().HasOne<Obligation>().WithMany().HasForeignKey(x => new { x.UserId, x.ObligationId }).HasPrincipalKey(x => new { x.UserId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PlannedPayment>().ToTable(t => t.HasCheckConstraint("planned_payment_terms",
            "\"TargetMinor\" > 0 AND (\"FixedMinor\" IS NULL OR (\"FixedMinor\" > 0 AND \"FixedMinor\" <= \"TargetMinor\")) AND (\"DebtId\" IS NULL) <> (\"ObligationId\" IS NULL) AND \"TargetOn\" >= \"StartOn\""));
        Owned<AiConsent>(b, "ai_consents");
        b.Entity<AiConsent>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<AiConsent>().Property(x => x.ConsentVersion).HasMaxLength(40);
        b.Entity<AiConsent>().ToTable(t => t.HasCheckConstraint("ai_consent_usage", "\"UsageCount\" >= 0"));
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
            if (entry.Entity is Payment or PaymentCorrection or DebtBalanceCorrection or AuditEvent or MutationReceipt or SavingsContribution or CardEntry or CardEntryAttachment or WeeklyReport)
                Rules.Require(entry.State == EntityState.Added, "IMMUTABLE_RECORD", "Financial confirmations and audit records are immutable.", 409);
        }
    }
}
