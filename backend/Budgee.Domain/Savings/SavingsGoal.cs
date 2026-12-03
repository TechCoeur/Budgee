using Budgee.Domain.Shared;

namespace Budgee.Domain.Savings;

public enum SavingsGoalStatus { Active, Suspended, Archived }

public sealed class SavingsGoal : OwnedRecord
{
    public string Name { get; set; } = "";
    public long TargetMinor { get; set; }
    public DateOnly? TargetOn { get; set; }
    // Outstanding virtual protection. A confirmed contribution consumes this
    // allocation and debits available cash, so it cannot be counted twice.
    public long PlannedMinor { get; set; }
    public SavingsGoalStatus Status { get; set; } = SavingsGoalStatus.Active;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class SavingsContribution : OwnedRecord
{
    public Guid GoalId { get; set; }
    // Corrections are negative, linked to an immutable original contribution.
    public long AmountMinor { get; set; }
    public long PlannedConsumedMinor { get; set; }
    public Guid? OriginalContributionId { get; set; }
    public string Reason { get; set; } = "";
    public DateTimeOffset ConfirmedAt { get; set; }
}
