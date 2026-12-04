using Budgee.Domain.Shared;
namespace Budgee.Domain.Reports;

// BG-35. An immutable snapshot of one local Monday–Sunday week. Historical totals use
// confirmed ledger facts only; projections and next actions are stored separately and
// describe the outlook on the day the report was generated.
public sealed class WeeklyReport : OwnedRecord
{
    public DateOnly WeekStart { get; set; }
    public DateOnly WeekEnd { get; set; }
    public string Timezone { get; set; } = "Asia/Manila";
    public DateTimeOffset GeneratedAt { get; set; }
    public int PolicyVersion { get; set; } = WeeklySummary.PolicyVersion;
    public long IncomeReceivedMinor { get; set; }
    public long ExpensePaymentsMinor { get; set; }
    public long DebtPaymentsMinor { get; set; }
    public long DebtPrincipalMinor { get; set; }
    public long DebtInterestMinor { get; set; }
    public long DebtFeesMinor { get; set; }
    public long DebtUnallocatedMinor { get; set; }
    public long CorrectionsMinor { get; set; }
    public long NetOutflowMinor { get; set; }
    public long SavingsContributedMinor { get; set; }
    public long SavingsCorrectedMinor { get; set; }
    public int PaymentCount { get; set; }
    public int CorrectionCount { get; set; }
    // JSON: correction links, projection and next actions (see WeeklySummary).
    public string DetailJson { get; set; } = "{}";
}
