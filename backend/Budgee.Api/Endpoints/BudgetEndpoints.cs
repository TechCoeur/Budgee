using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Budgee.Application.Planning;
using Budgee.Application.Account;
using Budgee.Api.Account;
using Budgee.Api.Security;
using Budgee.Application.Shared;
using Budgee.Application.Savings;
using Budgee.Application.Cards;
using Budgee.Domain.Cards;
using Budgee.Domain.Audit;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
using Budgee.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
namespace Budgee.Api.Endpoints;

public static class BudgetEndpoints
{
    public static void MapBudget(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization().RequireRateLimiting("user");
        api.MapGet("/security/session", (SessionSecurityService security, CancellationToken ct) => security.Status(ct));
        api.MapPost("/security/mfa/email/send", (SessionSecurityService security, CancellationToken ct) => security.SendEmailCode(ct));
        api.MapPost("/security/mfa/email/verify", (VerifyLoginCode input, SessionSecurityService security, CancellationToken ct) =>
            security.VerifyEmailCode(input.Code, ct));
        api.MapPost("/security/pin", (PinInput input, SessionSecurityService security, CancellationToken ct) => security.SetPin(input.Pin, ct));
        api.MapPost("/security/pin/verify", (PinInput input, SessionSecurityService security, CancellationToken ct) => security.VerifyPin(input.Pin, ct));
        api.MapPost("/security/pin/remove", async (SessionSecurityService security, CancellationToken ct) => { await security.RemovePin(ct); return Results.NoContent(); });
        api.MapPost("/security/pin/skip", async (SessionSecurityService security, CancellationToken ct) => { await security.SkipPin(ct); return Results.NoContent(); });
        api.MapPost("/security/pin/forgot", async (SessionSecurityService security, CancellationToken ct) => { await security.ForgotPin(ct); return Results.NoContent(); });
        api.MapGet("/privacy/consent", (AccountPrivacyService privacy, CancellationToken ct) => privacy.Consent(ct));
        api.MapPost("/privacy/consent", (AcceptPrivacyNotice input, AccountPrivacyService privacy, CancellationToken ct) =>
            privacy.Accept(input.NoticeVersion, ct));
        api.MapGet("/me/deletion", async (AccountPrivacyService privacy, CancellationToken ct) =>
            new DeletionStatus(await privacy.Phase(ct) ?? "active"));
        api.MapPost("/me/deletion", (ConfirmAccountDeletion input, AccountPrivacyService privacy, HttpContext context, CancellationToken ct) =>
            privacy.RequestDeletion(context.User.FindFirst("email")?.Value ?? "", input.Password, input.Confirmation, ct));
        api.MapGet("/me/export", async (AccountExportService export, AccountPrivacyService privacy, BudgeeDbContext db, CancellationToken ct) =>
        {
            // Keep all pages in one database snapshot so concurrent writes cannot split the export.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var snapshot = (await export.Generate(ct)) with { PrivacyConsent = await privacy.Consent(ct) };
            await transaction.CommitAsync(ct);
            return Results.Json(snapshot, statusCode: 200, contentType: "application/json");
        });
        api.MapGet("/me", async (IBudgetStore store, CancellationToken ct) =>
        {
            var wallet = (await store.List<Wallet>(ct: ct)).SingleOrDefault();
            return wallet is null ? Results.NotFound() : Results.Ok(wallet);
        });
        api.MapPost("/me", (CreateWallet input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => service.CreateWallet(input, ct), ct));
        api.MapPut("/me/preferences", (UpdateWalletPreferences input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => service.UpdatePreferences(input, ct), ct));
        api.MapPost("/me/adjustments", (AdjustAvailableCash input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => service.AdjustAvailableCash(input, ct), ct));
        api.MapGet("/income-events", (IBudgetStore store, CancellationToken ct) => store.List<IncomeEvent>(ct: ct));
        api.MapGet("/income-events/page", (Guid? afterId, int? limit, IBudgetStore store, CancellationToken ct) => store.Page<IncomeEvent>(afterId, limit ?? 100, ct));
        api.MapGet("/income-sources", async (IBudgetStore store, BudgetService service, CancellationToken ct) =>
        {
            var events = await store.List<IncomeEvent>(ct: ct);
            return Results.Ok(events.GroupBy(x => x.SourceId).Select(group =>
            {
                var first = group.OrderBy(x => x.ExpectedOn).First();
                var current = group.Where(x => x.ConfirmedAt is null && x.CancelledAt is null && x.ExpectedOn >= service.Today)
                    .OrderBy(x => x.ExpectedOn).FirstOrDefault() ?? first;
                var active = group.Any(x => x.SourceActive && x.ConfirmedAt is null && x.CancelledAt is null && x.ExpectedOn >= service.Today);
                var frequency = first.Frequency == Frequency.Once
                    ? Recurrence.Infer(first.AnchorOn, group.Select(x => x.ExpectedOn).ToList())
                    : first.Frequency;
                return new { id = group.Key, current.Name, current.AmountMinor, first.AnchorOn, frequency, active, current.IsPayday };
            }).OrderBy(x => x.Name));
        });
        api.MapPost("/income-sources", (CreateIncome input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => service.CreateIncome(input, ct), ct));
        api.MapPost("/income-events/{id:guid}/confirm", (Guid id, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input = new ReceiveIncome() }, () => service.ConfirmIncome(id, new ReceiveIncome(), ct), ct));
        api.MapPost("/income-events/{id:guid}/receive", (Guid id, ReceiveIncome input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.ConfirmIncome(id, input, ct), ct));
        api.MapPut("/income-events/{id:guid}", (Guid id, EditIncomeEvent input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.EditIncomeEvent(id, input, ct), ct));
        api.MapDelete("/income-events/{id:guid}", (Guid id, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id }, () => service.CancelIncomeEvent(id, ct), ct));
        api.MapPut("/income-sources/{id:guid}", (Guid id, EditIncomeSource input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.EditIncomeSource(id, input, ct), ct));
        api.MapPost("/income-sources/{id:guid}/extend", (Guid id, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id }, () => service.ExtendIncomeSource(id, ct), ct));
        api.MapGet("/debts", (IBudgetStore store, CancellationToken ct) => store.List<Debt>(ct: ct));
        api.MapGet("/cards", (CardService cards, CancellationToken ct) => cards.Summaries(ct));
        api.MapGet("/cards/{id:guid}/entries", async (Guid id, IBudgetStore store, CancellationToken ct) =>
            await store.Find<Card>(id, ct) is null ? Results.NotFound() : Results.Ok(
                (await store.List<CardEntry>(e => e.CardId == id, ct)).OrderByDescending(e => e.ActualOn).ThenByDescending(e => e.ConfirmedAt)));
        api.MapPost("/cards", (SaveCard input, CardService cards, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => cards.Create(input, ct), ct));
        api.MapPut("/cards/{id:guid}", (Guid id, SaveCard input, CardService cards, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => cards.Edit(id, input, ct), ct));
        api.MapPost("/cards/{id:guid}/entries", (Guid id, AddCardEntry input, CardService cards, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => cards.Add(id, input, ct), ct));
        api.MapGet("/card-entries", async (IBudgetStore store, CancellationToken ct) =>
            (await store.List<CardEntry>(ct: ct)).OrderByDescending(e => e.ActualOn).ThenByDescending(e => e.ConfirmedAt));
        api.MapGet("/card-entries/{id:guid}/approval-slip", async (Guid id, CardService cards, HttpContext context, CancellationToken ct) =>
        {
            var slip = await cards.Attachment(id, ct);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { slip.ContentType, slip.FileName, slip.Data });
        });
        api.MapPost("/card-entries/{id:guid}/correct", (Guid id, CorrectCardEntry input, CardService cards, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => cards.Correct(id, input, ct), ct));
        api.MapGet("/debts/page", (Guid? afterId, int? limit, IBudgetStore store, CancellationToken ct) => store.Page<Debt>(afterId, limit ?? 100, ct));
        api.MapPost("/debts", (CreateDebt input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => service.CreateDebt(input, ct), ct));
        api.MapPut("/debts/{id:guid}/future", (Guid id, ChangeFutureDebt input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.ChangeDebt(id, input, ct), ct));
        api.MapPost("/debts/{id:guid}/balance-correction", (Guid id, CorrectDebtBalance input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.CorrectDebtBalance(id, input, ct), ct));
        api.MapGet("/debt-balance-corrections", (IBudgetStore store, CancellationToken ct) => store.List<DebtBalanceCorrection>(ct: ct));
        api.MapGet("/debt-balance-corrections/page", (Guid? afterId, int? limit, IBudgetStore store, CancellationToken ct) => store.Page<DebtBalanceCorrection>(afterId, limit ?? 100, ct));
        api.MapPost("/expenses", (CreateExpense input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => service.CreateExpense(input, ct), ct));
        api.MapPut("/expenses/{id:guid}/future", (Guid id, ChangeFutureExpense input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.ChangeExpense(id, input, ct), ct));
        api.MapPost("/expenses/{id:guid}/cancel-future", (Guid id, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id }, () => service.CancelExpense(id, ct), ct));
        // BG-65: planned early or bulk payments with set-asides per payday.
        api.MapGet("/planned-payments", (BudgetService service, CancellationToken ct) => service.PlannedPayments(ct));
        api.MapPost("/planned-payments", (SavePlannedPayment input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => service.CreatePlannedPayment(input, ct), ct));
        api.MapPut("/planned-payments/{id:guid}", (Guid id, SavePlannedPayment input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.EditPlannedPayment(id, input, ct), ct));
        api.MapPost("/planned-payments/{id:guid}/cancel", (Guid id, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id }, () => service.CancelPlannedPayment(id, ct), ct));
        api.MapPost("/planned-payments/{id:guid}/complete", (Guid id, CompletePlannedPayment input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.CompletePlannedPayment(id, input, ct), ct));
        // BG-62: bills and obligations (utilities, rent, school fees). Paid per period via /obligations/{id}/pay.
        api.MapGet("/bills", (BudgetService service, CancellationToken ct) => service.Bills(ct));
        api.MapGet("/bills/categories", () => BillCategories.All);
        api.MapPost("/bills", (CreateBill input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => service.CreateBill(input, ct), ct));
        api.MapPut("/bills/{id:guid}/future", (Guid id, ChangeFutureBill input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.ChangeBill(id, input, ct), ct));
        api.MapPost("/bills/{id:guid}/cancel-future", (Guid id, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id }, () => service.CancelBill(id, ct), ct));
        api.MapGet("/obligations", (IBudgetStore store, CancellationToken ct) => store.List<Obligation>(ct: ct));
        api.MapGet("/obligations/statuses", async (IBudgetStore store, BudgetService service, CancellationToken ct) =>
            Results.Ok((await store.List<Obligation>(ct: ct)).Select(o => new {
                o.Id, o.DueOn, o.AmountMinor, o.PaidMinor, o.ReservedMinor,
                status = o.IsCancelled ? "cancelled" : o.PaidMinor >= o.AmountMinor ? "paid" :
                    o.DueOn < service.Today ? "overdue" : o.ReservedMinor == o.RemainingMinor ? "reserved" :
                    o.PaidMinor > 0 || o.ReservedMinor > 0 ? "partially_funded" : "scheduled"
            })));
        api.MapGet("/obligations/page", (Guid? afterId, int? limit, IBudgetStore store, CancellationToken ct) => store.Page<Obligation>(afterId, limit ?? 100, ct));
        api.MapPost("/obligations/{id:guid}/pay", (Guid id, ConfirmPayment input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.Pay(id, input, ct), ct));
        api.MapPost("/debts/{id:guid}/extra-payment", (Guid id, ConfirmExtraDebtPayment input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.PayExtraDebt(id, input, ct), ct));
        // BG-56: record and review payments inside a specific debt. Receipts are private and never listed with bytes.
        api.MapPost("/debts/{id:guid}/payments", (Guid id, RecordDebtPayment input, DebtPaymentService payments, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => payments.Record(id, input, ct), ct));
        api.MapGet("/debts/{id:guid}/payments", (Guid id, DebtPaymentService payments, CancellationToken ct) => payments.History(id, ct));
        api.MapGet("/debts/{id:guid}/report", (Guid id, DateOnly? from, DateOnly? to, DebtPaymentService payments, CancellationToken ct) =>
            payments.Report(id, from, to, ct));
        // BG-57: optional, consent-gated AI commentary on the report. The usage count is written in its own
        // transaction first; the AI call runs after it so no transaction is held open and no commentary is stored.
        api.MapGet("/ai/commentary", (DebtCommentaryService commentary, CancellationToken ct) => commentary.Status(ct));
        api.MapPost("/ai/consent", (AcceptAiConsent input, DebtCommentaryService commentary, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => commentary.Accept(input, ct), ct));
        api.MapPost("/ai/consent/withdraw", (DebtCommentaryService commentary, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { withdraw = true }, () => commentary.Withdraw(ct), ct));
        api.MapPost("/debts/{id:guid}/report/commentary", async (Guid id, DebtCommentaryRequest input, DebtCommentaryService commentary, IBudgetStore store, HttpContext context, CancellationToken ct) =>
        {
            await Write(context, store, new { id, input }, () => commentary.Reserve(id, ct), ct);
            context.Response.Headers.CacheControl = "no-store";
            return await commentary.Generate(id, input, ct);
        });
        api.MapGet("/payments/{id:guid}/receipt", async (Guid id, DebtPaymentService payments, HttpContext context, CancellationToken ct) =>
        {
            var receipt = await payments.Receipt(id, ct);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { receipt.ContentType, receipt.FileName, receipt.Data });
        });
        api.MapGet("/debts/strategy", async (DebtStrategyKind? strategy, long? monthlyExtraMinor, BudgetService service, BudgeeDbContext db, CancellationToken ct) =>
        {
            // Read-only guidance from one consistent snapshot; nothing is written.
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var result = await service.DebtStrategy(strategy ?? DebtStrategyKind.Snowball, monthlyExtraMinor, ct);
            await tx.RollbackAsync(ct);
            return Results.Ok(result);
        });
        api.MapGet("/debts/{id:guid}/extra-payment-guidance", (Guid id, BudgetService service, CancellationToken ct) => service.ExtraDebtGuidance(id, ct));
        api.MapGet("/obligations/{id:guid}/reservation-history", async (Guid id, IBudgetStore store, CancellationToken ct) =>
        {
            var item = await store.Find<Obligation>(id, ct);
            if (item is null) return Results.NotFound();
            var events = await store.List<AuditEvent>(e => e.EntityId == id &&
                (e.Action == "ReservationSet" || e.Action == "ReservationReleased" || e.Action == "ReservationConsumed"), ct);
            return Results.Ok(events.OrderBy(e => e.CreatedAt).ThenBy(e => e.Id));
        });
        api.MapPut("/obligations/{id:guid}/reservation", (Guid id, SetReservation input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.Reserve(id, input, ct), ct));
        api.MapGet("/payments", (IBudgetStore store, CancellationToken ct) => store.List<Payment>(ct: ct));
        api.MapGet("/payments/page", (Guid? afterId, int? limit, IBudgetStore store, CancellationToken ct) => store.Page<Payment>(afterId, limit ?? 100, ct));
        api.MapGet("/payment-corrections", (IBudgetStore store, CancellationToken ct) => store.List<PaymentCorrection>(ct: ct));
        api.MapGet("/payment-corrections/page", (Guid? afterId, int? limit, IBudgetStore store, CancellationToken ct) => store.Page<PaymentCorrection>(afterId, limit ?? 100, ct));
        api.MapPost("/payments/{id:guid}/reverse", (Guid id, ReversePayment input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.Reverse(id, input, ct), ct));
        api.MapPost("/payments/{id:guid}/correct", (Guid id, CorrectPayment input, BudgetService service, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => service.Correct(id, input, ct), ct));
        api.MapGet("/plans/current", async (DateOnly? horizonEnd, BudgetService service, BudgeeDbContext db, CancellationToken ct) =>
        {
            // A forecast sees one consistent set of wallet, income, and obligations during concurrent writes.
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var forecast = await service.Forecast(horizonEnd ?? service.Today.AddDays(30), ct);
            await tx.CommitAsync(ct); return Results.Ok(forecast);
        });
        // BG-55: read-only payday intervals. Same consistent snapshot as /plans/current.
        api.MapGet("/plans/paydays", async (DateOnly? horizonEnd, BudgetService service, BudgeeDbContext db, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var plan = await service.PaydayPlan(horizonEnd ?? service.Today.AddDays(62), ct);
            await tx.CommitAsync(ct); return Results.Ok(plan);
        });
        // BG-37: read-only "Can I afford this?" preview. No Idempotency-Key because nothing is written;
        // a stricter per-user limit applies because each call runs a full forecast twice.
        api.MapGet("/simulations/affordability", async (long amountMinor, DateOnly? on, DateOnly? horizonEnd,
            BudgetService service, PlanService plans, BudgeeDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var result = await service.Affordability(amountMinor, on, horizonEnd, ct);
            var accepted = await plans.Current(ct);
            await tx.RollbackAsync(ct);
            return Results.Ok(new { result, acceptedPlan = accepted?.Status ?? "none", calculatedAt = clock.GetUtcNow() });
        }).RequireRateLimiting("simulation");
        api.MapGet("/plans/accepted", async (PlanService plans, CancellationToken ct) =>
        {
            var version = await plans.Current(ct);
            return version is null ? Results.NotFound() : Results.Ok(version);
        });
        api.MapGet("/plans/history", (PlanService plans, CancellationToken ct) => plans.History(ct));
        api.MapGet("/notices", (Budgee.Application.Reminders.ReminderService reminders, CancellationToken ct) => reminders.Active(ct));
        api.MapPost("/notices/{id:guid}/read", (Guid id, Budgee.Application.Reminders.ReminderService reminders, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id }, () => reminders.Mark(id, false, ct), ct));
        api.MapPost("/notices/{id:guid}/dismiss", (Guid id, Budgee.Application.Reminders.ReminderService reminders, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id }, () => reminders.Mark(id, true, ct), ct));
        api.MapGet("/reminder-settings", (Budgee.Application.Reminders.ReminderService reminders, CancellationToken ct) => reminders.Preferences(ct));
        api.MapPut("/reminder-settings", (Budgee.Application.Reminders.ReminderPreferences input, Budgee.Application.Reminders.ReminderService reminders, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => reminders.Update(input, ct), ct));
        api.MapGet("/reports/weekly", (Budgee.Application.Reports.WeeklyReportService reports, CancellationToken ct) => reports.History(ct));
        api.MapGet("/reports/weekly/{id:guid}", (Guid id, Budgee.Application.Reports.WeeklyReportService reports, CancellationToken ct) => reports.Get(id, ct));
        // Generates the last completed week now if the scheduled job has not yet; returns the existing snapshot otherwise.
        api.MapPost("/reports/weekly/latest", (Budgee.Application.Reports.WeeklyReportService reports, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { }, () => reports.Generate(reports.LastCompletedWeek, ct), ct));
        api.MapGet("/milestones", (Budgee.Application.Milestones.MilestoneService milestones, CancellationToken ct) => milestones.Summary(ct));
        // Idempotent evaluation: the app calls it when opening Milestones; retries add nothing.
        api.MapPost("/milestones/evaluate", (Budgee.Application.Milestones.MilestoneService milestones, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { }, () => milestones.Evaluate(ct), ct));
        api.MapGet("/milestone-settings", (Budgee.Application.Milestones.MilestoneService milestones, CancellationToken ct) => milestones.Preferences(ct));
        api.MapPut("/milestone-settings", (Budgee.Application.Milestones.MilestonePreferences input, Budgee.Application.Milestones.MilestoneService milestones, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => milestones.Update(input, ct), ct));
        api.MapGet("/savings-goals", (SavingsService savings, CancellationToken ct) => savings.Goals(ct));
        api.MapGet("/savings-goals/{id:guid}", (Guid id, SavingsService savings, CancellationToken ct) => savings.Goal(id, ct));
        api.MapGet("/savings-goals/{id:guid}/contributions", (Guid id, SavingsService savings, CancellationToken ct) => savings.History(id, ct));
        api.MapGet("/savings-goals/{id:guid}/suspend-preview", (Guid id, SavingsService savings, CancellationToken ct) => savings.PreviewSuspension(id, ct));
        api.MapPost("/savings-goals", (CreateSavingsGoal input, SavingsService savings, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => savings.Create(input, ct), ct));
        api.MapPut("/savings-goals/{id:guid}", (Guid id, EditSavingsGoal input, SavingsService savings, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => savings.Edit(id, input, ct), ct));
        api.MapPost("/savings-goals/{id:guid}/contributions", (Guid id, RecordSavingsContribution input, SavingsService savings, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => savings.Contribute(id, input, ct), ct));
        api.MapPost("/savings-contributions/{id:guid}/correct", (Guid id, CorrectSavingsContribution input, SavingsService savings, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { id, input }, () => savings.Correct(id, input, ct), ct));
        api.MapPost("/plans/proposals", (DateOnly horizonEnd, PlanService plans, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, new { horizonEnd }, () => plans.Propose(horizonEnd, ct), ct));
        api.MapPost("/plans/accept", (AcceptPlan input, PlanService plans, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => plans.Accept(input, ct), ct));
        api.MapPost("/plans/override-preview", (OverridePlan input, PlanService plans, CancellationToken ct) => plans.Preview(input, ct));
        api.MapPost("/plans/override-confirm", (OverridePlan input, PlanService plans, IBudgetStore store, HttpContext context, CancellationToken ct) =>
            Write(context, store, input, () => plans.ConfirmOverride(input, ct), ct));
    }
    public sealed record AcceptPrivacyNotice(string NoticeVersion);
    public sealed record ConfirmAccountDeletion(string Password, string Confirmation);
    private static Task<TResult> Write<T, TResult>(HttpContext context, IBudgetStore store, T input, Func<Task<TResult>> action, CancellationToken ct)
    {
        Rules.Require(Guid.TryParse(context.Request.Headers["Idempotency-Key"], out var key), "IDEMPOTENCY_REQUIRED", "Provide a UUID Idempotency-Key header.");
        var data = context.Request.Method + " " + context.Request.Path + context.Request.QueryString + " " + JsonSerializer.Serialize(input);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
        return store.Mutate(key, fingerprint, action, ct);
    }
}
