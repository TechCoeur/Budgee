using Budgee.Domain.Shared;
using Budgee.Domain.Planning;
namespace Budgee.Domain.Income;

public sealed class IncomeEvent : OwnedRecord
{
    public Guid SourceId { get; set; }
    public string Name { get; set; } = "";
    public long AmountMinor { get; set; }
    public DateOnly ExpectedOn { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public long? ActualAmountMinor { get; set; }
    public DateOnly? ReceivedOn { get; set; }
    public DateOnly AnchorOn { get; set; }
    public Frequency Frequency { get; set; }
    public bool SourceActive { get; set; } = true;
    // BG-55: payday events start a payday interval. Other income still counts, but does not split intervals.
    public bool IsPayday { get; set; } = true;
    public DateTimeOffset? CancelledAt { get; set; }
}
