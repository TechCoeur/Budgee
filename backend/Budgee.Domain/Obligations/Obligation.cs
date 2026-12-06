using Budgee.Domain.Shared;
using Budgee.Domain.Planning;
namespace Budgee.Domain.Obligations;

// SetAside (BG-65) is never stored: it is a read-only planning line for a planned payment's set-aside.
public enum ObligationKind { EssentialExpense, DebtMinimum, OtherExpense, DebtAdditional, SetAside }
public sealed class Obligation : OwnedRecord
{
    public Guid SeriesId { get; set; }
    public string Name { get; set; } = "";
    public ObligationKind Kind { get; set; }
    public long AmountMinor { get; set; }
    public long? OriginalEstimateMinor { get; set; }
    public long PaidMinor { get; set; }
    public long ReservedMinor { get; set; }
    public DateOnly DueOn { get; set; }
    public Guid? DebtId { get; set; }
    public string Category { get; set; } = "Other";
    public bool IsVariable { get; set; }
    // BG-62: a bill or obligation for home, family or work (utilities, rent, school fees). Not borrowed
    // money: it has no balance or payoff, and it never appears with debts or loans.
    public bool IsBill { get; set; }
    public bool IsCancelled { get; set; }
    public long RemainingMinor => AmountMinor - PaidMinor;
    public long ActualVarianceMinor => OriginalEstimateMinor is { } estimate ? PaidMinor - estimate : 0;
}
public static class BillCategories
{
    public static readonly string[] All = ["Utilities", "Rent or mortgage", "Internet and phone", "Insurance", "School", "Subscriptions", "Other"];
}
public sealed class Debt : OwnedRecord
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "Other";
    public long BalanceMinor { get; set; }
    public long MinimumMinor { get; set; }
    public int? AnnualRateBps { get; set; }
    public DateOnly NextDueOn { get; set; }
    public Frequency Frequency { get; set; }
    // BG-63: optional maturity date and a different amount due at the end of the term.
    public DateOnly? EndsOn { get; set; }
    public long? EndFeeMinor { get; set; }
    public string? EndFeeLabel { get; set; }
    /// <summary>True when the end-of-term amount replaces the regular payment due on the end date (balloon or final payment).</summary>
    public bool EndFeeReplacesLast { get; set; }
}
public sealed class DebtBalanceCorrection : OwnedRecord
{
    public Guid DebtId { get; set; }
    public long PreviousBalanceMinor { get; set; }
    public long NewBalanceMinor { get; set; }
    public string Reason { get; set; } = "";
    public DateTimeOffset ConfirmedAt { get; set; }
}
public sealed class Payment : OwnedRecord
{
    public Guid ObligationId { get; set; }
    public long AmountMinor { get; set; }
    public long? PrincipalMinor { get; set; }
    public long? InterestMinor { get; set; }
    public long? FeesMinor { get; set; }
    public bool AllocationUnknown { get; set; }
    public DateOnly ActualOn { get; set; }
    public string Reason { get; set; } = "";
    // BG-56: optional creditor transaction/reference number and private receipt image.
    public string? Reference { get; set; }
    public bool HasReceipt { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; }
}
// One private receipt image per payment. The API never includes bytes in history lists.
public sealed class PaymentReceipt : OwnedRecord
{
    public Guid PaymentId { get; set; }
    public string ContentType { get; set; } = "";
    public string FileName { get; set; } = "";
    public byte[] Data { get; set; } = [];
}
public enum CorrectionKind { Reversal, Refund, Adjustment }
public sealed class PaymentCorrection : OwnedRecord
{
    public Guid OriginalPaymentId { get; set; }
    public CorrectionKind Kind { get; set; }
    public long AmountMinor { get; set; }
    public long? PrincipalMinor { get; set; }
    public string Reason { get; set; } = "";
    public DateTimeOffset ConfirmedAt { get; set; }
}
