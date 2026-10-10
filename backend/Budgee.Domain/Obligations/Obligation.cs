using Budgee.Domain.Shared;
namespace Budgee.Domain.Obligations;

public enum ObligationKind { EssentialExpense, DebtMinimum, OtherExpense }
public sealed class Obligation : OwnedRecord
{
    public Guid SeriesId { get; set; }
    public string Name { get; set; } = "";
    public ObligationKind Kind { get; set; }
    public long AmountMinor { get; set; }
    public long PaidMinor { get; set; }
    public long ReservedMinor { get; set; }
    public DateOnly DueOn { get; set; }
    public Guid? DebtId { get; set; }
    public long RemainingMinor => AmountMinor - PaidMinor;
}
public sealed class Debt : OwnedRecord
{
    public string Name { get; set; } = "";
    public long BalanceMinor { get; set; }
    public long MinimumMinor { get; set; }
    public int AnnualRateBps { get; set; }
}
public sealed class Payment : OwnedRecord
{
    public Guid ObligationId { get; set; }
    public long AmountMinor { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; }
}
