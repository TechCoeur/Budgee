using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Budgee.Api.Jobs;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Reports;
using Budgee.Domain.Savings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Budgee.Tests;

// BG-35 domain rules: local week boundaries, history versus projection, correction policy.
public sealed class WeeklySummaryTests
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private static readonly DateOnly Week = new(2026, 11, 23); // Monday
    private static readonly Guid User = Guid.NewGuid();
    private static Obligation Expense() => new() { UserId = User, Name = "Groceries", AmountMinor = 1_000_000, DueOn = Week, Kind = ObligationKind.EssentialExpense };
    private static Obligation DebtDue() => new() { UserId = User, Name = "Loan", AmountMinor = 1_000_000, DueOn = Week, Kind = ObligationKind.DebtMinimum, DebtId = Guid.NewGuid() };
    private static WeeklyInput Input(DateOnly week, IReadOnlyList<PaymentFact>? payments = null, IReadOnlyList<CorrectionFact>? corrections = null,
        IReadOnlyList<IncomeEvent>? income = null, IReadOnlyList<SavingsContribution>? savings = null, DateOnly? asOf = null) =>
        new(week, Manila, asOf ?? week.AddDays(7), payments ?? [], corrections ?? [], income ?? [], savings ?? [], [], []);

    [Fact]
    public void PaymentNearTheUtcWeekBoundaryBelongsToOneLocalWeek()
    {
        var expense = Expense();
        // Sunday 23:30 in Manila is still Sunday 15:30 UTC; Monday 00:30 in Manila is Sunday 16:30 UTC.
        var sundayLate = new Payment { UserId = User, ObligationId = expense.Id, AmountMinor = 100, ActualOn = new(2026, 11, 29), ConfirmedAt = new(2026, 11, 29, 15, 30, 0, TimeSpan.Zero) };
        var legacyMondayEarly = new Payment { UserId = User, ObligationId = expense.Id, AmountMinor = 200, ActualOn = DateOnly.MinValue, ConfirmedAt = new(2026, 11, 29, 16, 30, 0, TimeSpan.Zero) };
        PaymentFact[] facts = [new(sundayLate, expense), new(legacyMondayEarly, expense), new(sundayLate, expense)];

        var (first, _) = WeeklySummary.Calculate(Input(Week, facts));
        var (second, _) = WeeklySummary.Calculate(Input(Week.AddDays(7), facts));

        Assert.Equal(100, first.ExpensePaymentsMinor);
        Assert.Equal(1, first.PaymentCount);
        Assert.Equal(200, second.ExpensePaymentsMinor);
        Assert.Equal(new DateOnly(2026, 11, 29), first.WeekEnd);
        Assert.Throws<ArgumentException>(() => WeeklySummary.Calculate(Input(Week.AddDays(1))));
    }

    [Fact]
    public void ExpectedIncomeAppearsOnlyAsALabelledProjection()
    {
        var expense = Expense();
        var paid = new Payment { UserId = User, ObligationId = expense.Id, AmountMinor = 200_000, ActualOn = Week.AddDays(2), ConfirmedAt = DateTimeOffset.UtcNow };
        var asOf = Week.AddDays(7);
        var expected = new IncomeEvent { UserId = User, Name = "Salary", AmountMinor = 300_000, ExpectedOn = asOf.AddDays(3) };
        var received = new IncomeEvent { UserId = User, Name = "Refund", AmountMinor = 50_000, ActualAmountMinor = 40_000, ExpectedOn = Week, ReceivedOn = Week.AddDays(1), ConfirmedAt = DateTimeOffset.UtcNow };

        var (report, detail) = WeeklySummary.Calculate(Input(Week, [new(paid, expense)], income: [expected, received], asOf: asOf));

        Assert.Equal(200_000, report.ExpensePaymentsMinor);
        Assert.Equal(200_000, report.NetOutflowMinor);
        Assert.Equal(40_000, report.IncomeReceivedMinor);
        Assert.Equal(300_000, detail.Projection.ExpectedIncomeMinor);
        Assert.Equal(asOf, detail.Projection.AsOf);
        Assert.Equal(asOf.AddDays(6), detail.Projection.Through);
        Assert.Single(detail.Projection.ExpectedIncome);
    }

    [Fact]
    public void LinkedReversalsReconcileInsteadOfCountingAsSeparateSpending()
    {
        var expense = Expense();
        var debt = DebtDue();
        var sameWeek = new Payment { UserId = User, ObligationId = expense.Id, AmountMinor = 1_000, ActualOn = Week.AddDays(1) };
        var debtPayment = new Payment { UserId = User, ObligationId = debt.Id, AmountMinor = 5_000, PrincipalMinor = 4_000, InterestMinor = 900, FeesMinor = 100, ActualOn = Week.AddDays(2) };
        var reversal = new PaymentCorrection { UserId = User, OriginalPaymentId = sameWeek.Id, Kind = CorrectionKind.Reversal, AmountMinor = 1_000, ConfirmedAt = new(2026, 11, 26, 2, 0, 0, TimeSpan.Zero) };
        // Refund of the debt payment confirmed in the following local week.
        var refund = new PaymentCorrection { UserId = User, OriginalPaymentId = debtPayment.Id, Kind = CorrectionKind.Refund, AmountMinor = 500, PrincipalMinor = 500, ConfirmedAt = new(2026, 11, 29, 17, 0, 0, TimeSpan.Zero) };
        PaymentFact[] payments = [new(sameWeek, expense), new(debtPayment, debt)];
        CorrectionFact[] corrections = [new(reversal, sameWeek, expense), new(refund, debtPayment, debt)];

        var (first, firstDetail) = WeeklySummary.Calculate(Input(Week, payments, corrections));
        var (second, secondDetail) = WeeklySummary.Calculate(Input(Week.AddDays(7), payments, corrections));

        Assert.Equal(1_000, first.ExpensePaymentsMinor);
        Assert.Equal(1_000, first.CorrectionsMinor);
        Assert.Equal(5_000, first.NetOutflowMinor);
        Assert.Equal(4_000, first.DebtPrincipalMinor);
        Assert.Equal(900, first.DebtInterestMinor);
        var link = Assert.Single(firstDetail.Corrections);
        Assert.Equal(sameWeek.Id, link.OriginalPaymentId);
        Assert.True(link.OriginalInThisWeek);
        Assert.Equal(new Reconciliation(6_000, 1_000, 5_000), firstDetail.Reconciliation);

        Assert.Equal(0, second.PaymentCount);
        Assert.Equal(-500, second.NetOutflowMinor);
        Assert.Equal(-500, second.DebtPrincipalMinor);
        Assert.False(Assert.Single(secondDetail.Corrections).OriginalInThisWeek);
        // Across weeks: ledger payments 6,000 minus corrections 1,500.
        Assert.Equal(4_500, first.NetOutflowMinor + second.NetOutflowMinor);
    }

    [Fact]
    public void ZeroActivityWeekHasZeroTotalsAndUnknownAllocationsAreFlagged()
    {
        var (empty, emptyDetail) = WeeklySummary.Calculate(Input(Week));
        Assert.Equal(0, empty.NetOutflowMinor);
        Assert.Empty(emptyDetail.NextActions);

        var debt = DebtDue();
        var unknown = new Payment { UserId = User, ObligationId = debt.Id, AmountMinor = 700, AllocationUnknown = true, ActualOn = Week };
        var goal = Guid.NewGuid();
        var contribution = new SavingsContribution { UserId = User, GoalId = goal, AmountMinor = 300, ConfirmedAt = new(2026, 11, 24, 1, 0, 0, TimeSpan.Zero) };
        var correction = new SavingsContribution { UserId = User, GoalId = goal, AmountMinor = -100, OriginalContributionId = contribution.Id, ConfirmedAt = new(2026, 11, 25, 1, 0, 0, TimeSpan.Zero) };
        var (report, detail) = WeeklySummary.Calculate(Input(Week, [new(unknown, debt)], savings: [contribution, correction]));
        Assert.Equal(700, report.DebtUnallocatedMinor);
        Assert.Equal(0, report.DebtPrincipalMinor);
        Assert.Equal(300, report.SavingsContributedMinor);
        Assert.Equal(-100, report.SavingsCorrectedMinor);
        Assert.Contains(detail.NextActions, a => a.Code == "ALLOCATE_DEBT_PAYMENTS" && a.Count == 1);
    }
}

// BG-35 end to end: retry-safe generation, tenant-scoped history and the scheduled job.
public sealed class WeeklyReportApiTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);
    private static DateOnly LastWeek => WeeklySummary.WeekStartOf(Today).AddDays(-7);

    [Fact]
    public async Task LatestReportIsGeneratedOnceAndVisibleOnlyToItsOwner()
    {
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        using var other = fixture.Client(Guid.NewGuid());
        await Write(client, "/me", new { availableMinor = 1_000_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        await Write(other, "/me", new { availableMinor = 1_000, bufferMinor = 0, plannedSavingsMinor = 0 });
        var expense = await Json(await Write(client, "/expenses", new { name = "Groceries", amountMinor = 200_000, firstOn = Today, frequency = "Once", essential = true }));
        var obligation = (await client.GetFromJsonAsync<JsonElement>("/api/v1/obligations")).EnumerateArray()
            .Single(o => o.GetProperty("seriesId").GetGuid() == expense.GetProperty("id").GetGuid()).GetProperty("id").GetGuid();
        await Write(client, $"/obligations/{obligation}/pay", new { amountMinor = 200_000, actualOn = LastWeek.AddDays(3) });
        await Write(client, "/income-sources", new { name = "Salary", amountMinor = 300_000, firstOn = Today.AddDays(2), frequency = "Once" });

        var first = await Json(await Write(client, "/reports/weekly/latest", new { }));
        var second = await Json(await Write(client, "/reports/weekly/latest", new { }));
        Assert.Equal(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());

        var history = await client.GetFromJsonAsync<JsonElement>("/api/v1/reports/weekly");
        var report = Assert.Single(history.EnumerateArray());
        Assert.Equal(LastWeek.ToString("yyyy-MM-dd"), report.GetProperty("weekStart").GetString());
        Assert.Equal(200_000, report.GetProperty("expensePaymentsMinor").GetInt64());
        Assert.Equal(0, report.GetProperty("incomeReceivedMinor").GetInt64());
        Assert.Equal(300_000, report.GetProperty("detail").GetProperty("projection").GetProperty("expectedIncomeMinor").GetInt64());

        var id = report.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/reports/weekly/{id}")).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<JsonElement>("/api/v1/reports/weekly")).EnumerateArray());
    }

    [Fact]
    public async Task ScheduledWeeklyJobCreatesOneSnapshotAcrossRetries()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DeletionWorker"] = fixture.WorkerConnection(),
            ["ASPNETCORE_ENVIRONMENT"] = "Testing"
        }).Build();
        var runner = new ScheduledJobRunner(config, fixture.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<ScheduledJobRunner>.Instance);
        while (await runner.ProcessNext(CancellationToken.None) is not null) { }
        var owner = Guid.NewGuid();
        using var client = fixture.Client(owner);
        await Write(client, "/me", new { availableMinor = 5_000, bufferMinor = 0, plannedSavingsMinor = 0 });

        await runner.EnqueueDue(CancellationToken.None);
        ClaimedJob? weekly = null;
        while (await runner.Claim(CancellationToken.None) is { } job)
        {
            if (job.UserId == owner && job.Kind == "weekly_report") { weekly = job; break; }
            await runner.Process(job, CancellationToken.None);
        }
        Assert.NotNull(weekly);
        Assert.Equal(LastWeek, weekly.RunOn);
        // Crash before finishing, then a second run of the same job.
        await runner.Run(weekly, CancellationToken.None);
        Assert.Equal(JobOutcome.Succeeded, await runner.Process(weekly, CancellationToken.None));
        // A user's manual request for the same week returns the scheduled snapshot.
        await Write(client, "/reports/weekly/latest", new { });
        var report = Assert.Single((await client.GetFromJsonAsync<JsonElement>("/api/v1/reports/weekly")).EnumerateArray());
        Assert.Equal(0, report.GetProperty("netOutflowMinor").GetInt64());
    }

    private static async Task<HttpResponseMessage> Write(HttpClient client, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1" + path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await client.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, path + " " + await response.Content.ReadAsStringAsync());
        return response;
    }
    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();
}
