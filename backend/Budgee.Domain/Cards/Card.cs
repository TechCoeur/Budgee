using Budgee.Domain.Shared;

namespace Budgee.Domain.Cards;

public enum CardKind { Credit, Debit }
public enum CardPeriod { StatementCycle, Weekly, Monthly }
public enum CardEntryKind { Purchase, Refund, CreditPayment, DebitDeposit, DebitWithdrawal, Correction,
    // A balance the credit card already carried before it was added to Budgee. It raises the card's
    // debt and schedules its payoff, but it is not new spending in any budget period.
    ExistingBalance }
public enum CardPaymentPlan { OneTime, Installments }

public sealed class Card : OwnedRecord
{
    public string Name { get; set; } = "";
    public string Institution { get; set; } = "";
    public string? LastFour { get; set; }
    public CardKind Kind { get; set; }
    public Guid? DebtId { get; set; }
    public CardPeriod Period { get; set; }
    public int? CutoffDay { get; set; }
    public int? DueDay { get; set; }
    public long CapMinor { get; set; }
    public long? CreditLimitMinor { get; set; }
    public int WarningPercent { get; set; } = 80;
    public bool AlertsEnabled { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
}

// Append-only entries. A correction cancels one earlier entry and reverses its cash/debt effect.
public sealed class CardEntry : OwnedRecord
{
    public Guid CardId { get; set; }
    public CardEntryKind Kind { get; set; }
    public Guid? OriginalEntryId { get; set; }
    public Guid? PaymentId { get; set; }
    public long AmountMinor { get; set; }
    public DateOnly ActualOn { get; set; }
    public string Note { get; set; } = "";
    public string? Merchant { get; set; }
    public string? ItemReference { get; set; }
    public CardPaymentPlan PaymentPlan { get; set; }
    public int? InstallmentMonths { get; set; }
    public long? ExpectedInterestMinor { get; set; }
    public int? ExpectedInterestRateBps { get; set; }
    public bool HasApprovalSlip { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; }
}

// One private approval image per entry. The API never includes bytes in activity lists.
public sealed class CardEntryAttachment : OwnedRecord
{
    public Guid CardEntryId { get; set; }
    public string ContentType { get; set; } = "";
    public string FileName { get; set; } = "";
    public byte[] Data { get; set; } = [];
}
