using Budgee.Domain.Shared;
namespace Budgee.Domain.Income;

public sealed class IncomeEvent : OwnedRecord
{
    public Guid SourceId { get; set; }
    public string Name { get; set; } = "";
    public long AmountMinor { get; set; }
    public DateOnly ExpectedOn { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
}
