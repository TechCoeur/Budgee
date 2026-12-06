using Budgee.Application.Shared;
using Budgee.Domain.Ai;
using Budgee.Domain.Audit;
using Budgee.Domain.Cards;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Milestones;
using Budgee.Domain.Savings;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;

namespace Budgee.Application.Account;

public sealed record AccountExport(int SchemaVersion, DateTimeOffset GeneratedAt, string Currency, string Timezone,
    IReadOnlyList<Wallet> Wallets, IReadOnlyList<IncomeEvent> IncomeEvents,
    IReadOnlyList<Debt> Debts, IReadOnlyList<DebtBalanceCorrection> DebtBalanceCorrections,
    IReadOnlyList<Obligation> Obligations, IReadOnlyList<Payment> Payments,
    IReadOnlyList<PaymentCorrection> PaymentCorrections, IReadOnlyList<SavingsGoal> SavingsGoals,
    IReadOnlyList<SavingsContribution> SavingsContributions, IReadOnlyList<AuditEvent> AuditEvents)
{
    public PrivacyConsent? PrivacyConsent { get; init; }
    public IReadOnlyList<Card> Cards { get; init; } = [];
    public IReadOnlyList<CardEntry> CardEntries { get; init; } = [];
    public IReadOnlyList<CardEntryAttachment> CardEntryAttachments { get; init; } = [];
    public IReadOnlyList<PaymentReceipt> PaymentReceipts { get; init; } = [];
    public IReadOnlyList<Milestone> Milestones { get; init; } = [];
    public IReadOnlyList<MilestoneSettings> MilestoneSettings { get; init; } = [];
    public IReadOnlyList<PlannedPayment> PlannedPayments { get; init; } = [];
    public IReadOnlyList<AiConsent> AiConsents { get; init; } = [];
}

public sealed record PrivacyConsent(string NoticeVersion, DateTimeOffset AcceptedAt);

public sealed class AccountExportService(IBudgetStore store, TimeProvider clock)
{
    private async Task<IReadOnlyList<T>> All<T>(CancellationToken ct) where T : OwnedRecord
    {
        var records = new List<T>();
        Guid? cursor = null;
        do
        {
            var page = await store.Page<T>(cursor, 200, ct);
            records.AddRange(page.Items);
            Rules.Require(page.NextCursor != cursor || cursor is null,
                "EXPORT_CURSOR", "Could not safely complete the export.", 409);
            cursor = page.NextCursor;
        } while (cursor is not null);
        return records;
    }
    public async Task<AccountExport> Generate(CancellationToken ct)
    {
        var wallets = await All<Wallet>(ct);
        var wallet = wallets.SingleOrDefault();
        return new(1, clock.GetUtcNow(), wallet?.Currency ?? "PHP", wallet?.Timezone ?? "Asia/Manila",
            wallets, await All<IncomeEvent>(ct), await All<Debt>(ct),
            await All<DebtBalanceCorrection>(ct), await All<Obligation>(ct),
            await All<Payment>(ct), await All<PaymentCorrection>(ct),
            await All<SavingsGoal>(ct), await All<SavingsContribution>(ct),
            await All<AuditEvent>(ct))
        {
            Cards = await All<Card>(ct),
            CardEntries = await All<CardEntry>(ct),
            CardEntryAttachments = await All<CardEntryAttachment>(ct),
            PaymentReceipts = await All<PaymentReceipt>(ct),
            Milestones = await All<Milestone>(ct),
            MilestoneSettings = await All<MilestoneSettings>(ct),
            PlannedPayments = await All<PlannedPayment>(ct),
            AiConsents = await All<AiConsent>(ct)
        };
    }
}
