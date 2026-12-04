using Budgee.Domain.Shared;
namespace Budgee.Domain.Milestones;

// BG-38. Acknowledgements for sustainable behaviour, earned from verified records only.
// They count actions (bills paid on time, contributions made), never income or amounts.
public sealed class MilestoneSettings : OwnedRecord
{
    public bool Enabled { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
}

// One row per (user, DedupKey): retries and re-evaluation never duplicate an acknowledgement.
// If a correction removes the basis, WithdrawnAt is set quietly; re-earning clears it.
public sealed class Milestone : OwnedRecord
{
    public string Code { get; set; } = "";
    public string DedupKey { get; set; } = "";
    public Guid? SubjectId { get; set; }
    public DateOnly EarnedOn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
}

public sealed record MilestoneFacts(int OnTimePayments, IReadOnlyList<Guid> ClearedDebts,
    int SavingsContributions, IReadOnlyList<Guid> ReachedGoals, bool HasShortage);
public sealed record MilestoneKey(string Code, string DedupKey, Guid? SubjectId);
public sealed record MilestoneProgress(int OnTimePayments, int? NextOnTimeTarget, int ClearedDebts, int OpenDebts,
    int SavingsContributions, int? NextContributionTarget, int ReachedGoals, int ActiveGoals);

public static class MilestoneRules
{
    public static readonly int[] OnTimeTargets = [1, 5, 10, 25, 50];
    public static readonly int[] ContributionTargets = [1, 5, 10, 25];

    // Everything the current verified records support. Awarding is a separate decision:
    // nothing new is awarded while the plan has a shortage (see Awardable).
    public static IReadOnlyList<MilestoneKey> Qualifying(MilestoneFacts facts) =>
    [
        .. OnTimeTargets.Where(t => facts.OnTimePayments >= t).Select(t => new MilestoneKey("on_time_payments", $"on_time_payments:{t}", null)),
        .. facts.ClearedDebts.Select(id => new MilestoneKey("debt_cleared", $"debt_cleared:{id}", id)),
        .. ContributionTargets.Where(t => facts.SavingsContributions >= t).Select(t => new MilestoneKey("savings_contributions", $"savings_contributions:{t}", null)),
        .. facts.ReachedGoals.Select(id => new MilestoneKey("savings_goal_reached", $"savings_goal_reached:{id}", id))
    ];

    // Never reward a choice that leaves required commitments unfunded: while any bill or
    // minimum is short, new acknowledgements wait until the plan is covered again.
    public static bool Awardable(MilestoneFacts facts) => !facts.HasShortage;

    public static int? Next(int[] targets, int count) => targets.Cast<int?>().FirstOrDefault(t => t > count);

    // Supportive, amount-free wording.
    public static string Title(string dedupKey, string? subjectName) => dedupKey.Split(':') switch
    {
        ["on_time_payments", "1"] => "First bill paid on time",
        ["on_time_payments", var n] => $"{n} bills paid on time",
        ["debt_cleared", _] => subjectName is null ? "A debt paid off" : $"{subjectName} paid off",
        ["savings_contributions", "1"] => "First savings contribution",
        ["savings_contributions", var n] => $"{n} savings contributions",
        ["savings_goal_reached", _] => subjectName is null ? "Savings goal reached" : $"{subjectName} goal reached",
        _ => "Milestone"
    };
}
