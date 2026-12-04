using System.Text.Json;
using Budgee.Application.Planning;
using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Reports;
using Budgee.Domain.Savings;
using Budgee.Domain.Shared;

namespace Budgee.Application.Reports;

public sealed record WeeklyReportView(Guid Id, DateOnly WeekStart, DateOnly WeekEnd, string Timezone, DateTimeOffset GeneratedAt,
    int PolicyVersion, string Currency, long IncomeReceivedMinor, long ExpensePaymentsMinor, long DebtPaymentsMinor,
    long DebtPrincipalMinor, long DebtInterestMinor, long DebtFeesMinor, long DebtUnallocatedMinor,
    long CorrectionsMinor, long NetOutflowMinor, long SavingsContributedMinor, long SavingsCorrectedMinor,
    int PaymentCount, int CorrectionCount, WeeklyDetail Detail);

public sealed class WeeklyReportService(IBudgetStore store, BudgetService budget, ICurrentUser user, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    public DateOnly LastCompletedWeek => WeeklySummary.WeekStartOf(budget.Today).AddDays(-7);

    // Retry-safe: an existing snapshot for the week is returned unchanged, never regenerated.
    public async Task<MutationResult> Generate(DateOnly weekStart, CancellationToken ct)
    {
        Rules.Require(weekStart == WeeklySummary.WeekStartOf(weekStart), "INVALID_WEEK", "Weeks start on Monday.");
        Rules.Require(weekStart <= LastCompletedWeek && weekStart >= LastCompletedWeek.AddDays(-7 * 52), "INVALID_WEEK",
            "Choose a completed week from the past year.");
        var existing = (await store.List<WeeklyReport>(r => r.WeekStart == weekStart, ct)).SingleOrDefault();
        if (existing is not null) return new(existing.Id);
        await budget.Wallet(ct);

        var end = weekStart.AddDays(6);
        // Instants that could fall on these local dates in any supported zone.
        var from = new DateTimeOffset(weekStart.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1);
        var to = new DateTimeOffset(end.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(2);
        var payments = await store.List<Payment>(p => p.ActualOn >= weekStart && p.ActualOn <= end
            || p.ActualOn == DateOnly.MinValue && p.ConfirmedAt >= from && p.ConfirmedAt < to, ct);
        var corrections = await store.List<PaymentCorrection>(c => c.ConfirmedAt >= from && c.ConfirmedAt < to, ct);
        var originalIds = corrections.Select(c => c.OriginalPaymentId).Except(payments.Select(p => p.Id)).ToList();
        var originals = payments.Concat(originalIds.Count == 0 ? [] : await store.List<Payment>(p => originalIds.Contains(p.Id), ct))
            .ToDictionary(p => p.Id);
        var obligationIds = originals.Values.Select(p => p.ObligationId).Distinct().ToList();
        var obligations = (obligationIds.Count == 0 ? [] : await store.List<Obligation>(o => obligationIds.Contains(o.Id), ct)).ToDictionary(o => o.Id);

        var today = budget.Today;
        var through = today.AddDays(6);
        var income = await store.List<IncomeEvent>(i => i.ConfirmedAt != null && (i.ReceivedOn >= weekStart && i.ReceivedOn <= end
            || i.ReceivedOn == null && i.ConfirmedAt >= from && i.ConfirmedAt < to)
            || i.ConfirmedAt == null && i.CancelledAt == null && i.ExpectedOn <= through, ct);
        var savings = await store.List<SavingsContribution>(s => s.ConfirmedAt >= from && s.ConfirmedAt < to, ct);
        var open = await store.List<Obligation>(o => !o.IsCancelled && o.PaidMinor < o.AmountMinor && o.DueOn <= through, ct);
        var forecast = await budget.Forecast(through, ct);

        var (report, detail) = WeeklySummary.Calculate(new(weekStart, Manila, today,
            payments.Select(p => new PaymentFact(p, obligations[p.ObligationId])).ToList(),
            corrections.Select(c => new CorrectionFact(c, originals[c.OriginalPaymentId], obligations[originals[c.OriginalPaymentId].ObligationId])).ToList(),
            income, savings, open, forecast.Shortages));
        report.UserId = user.Id;
        report.GeneratedAt = clock.GetUtcNow();
        report.DetailJson = JsonSerializer.Serialize(detail, Json);
        store.Add(report);
        store.Add(new AuditEvent { UserId = user.Id, Action = "WeeklyReportGenerated", EntityId = report.Id, CreatedAt = report.GeneratedAt });
        return new(report.Id);
    }

    public async Task<IReadOnlyList<WeeklyReportView>> History(CancellationToken ct) =>
        (await store.List<WeeklyReport>(ct: ct)).OrderByDescending(r => r.WeekStart).Select(View).ToList();

    public async Task<WeeklyReportView> Get(Guid id, CancellationToken ct) =>
        View(await store.Find<WeeklyReport>(id, ct) ?? throw new RuleViolation("NOT_FOUND", "Report not found.", 404));

    private static WeeklyReportView View(WeeklyReport r) => new(r.Id, r.WeekStart, r.WeekEnd, r.Timezone, r.GeneratedAt, r.PolicyVersion, "PHP",
        r.IncomeReceivedMinor, r.ExpensePaymentsMinor, r.DebtPaymentsMinor, r.DebtPrincipalMinor, r.DebtInterestMinor, r.DebtFeesMinor,
        r.DebtUnallocatedMinor, r.CorrectionsMinor, r.NetOutflowMinor, r.SavingsContributedMinor, r.SavingsCorrectedMinor,
        r.PaymentCount, r.CorrectionCount, JsonSerializer.Deserialize<WeeklyDetail>(r.DetailJson, Json)!);
}
