using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Identity;
using Budgee.Domain.Income;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
using System.Text.Json;
namespace Budgee.Application.Planning;

public sealed record CreateWallet(long AvailableMinor, long BufferMinor, long PlannedSavingsMinor);
public sealed record UpdateWalletPreferences(long BufferMinor, long PlannedSavingsMinor, string? Currency = null, string? Timezone = null);
public sealed record AdjustAvailableCash(long AvailableMinor, string Reason);
public sealed record CreateIncome(string Name, long AmountMinor, DateOnly FirstOn, Frequency Frequency);
public sealed record ReceiveIncome(long? ActualAmountMinor = null, DateOnly? ReceivedOn = null);
public sealed record EditIncomeSource(string Name, long AmountMinor, bool Active = true);
public sealed record EditIncomeEvent(long AmountMinor, DateOnly ExpectedOn);
public sealed record CreateExpense(string Name, long AmountMinor, DateOnly FirstOn, Frequency Frequency, bool Essential);
public sealed record CreateDebt(string Name, long BalanceMinor, long MinimumMinor, int AnnualRateBps, DateOnly DueOn);
public sealed record ConfirmPayment(long AmountMinor);
public sealed record SetReservation(long AmountMinor);
public sealed record MutationResult(Guid Id);

public sealed class BudgetService(IBudgetStore store, ICurrentUser user, TimeProvider clock)
{
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);
    public async Task<Wallet> Wallet(CancellationToken ct = default) => (await store.List<Wallet>(ct: ct)).SingleOrDefault()
        ?? throw new RuleViolation("SETUP_REQUIRED", "Set up your confirmed available money first.", 409);
    private void Audit(string action, Guid id) => store.Add(new AuditEvent { UserId = user.Id, Action = action, EntityId = id, CreatedAt = clock.GetUtcNow() });
    private void FutureDate(DateOnly date) => Rules.Require(date >= Today && date <= Today.AddDays(366), "INVALID_DATE", "Choose a date from today through the next year.");

    public async Task<MutationResult> CreateWallet(CreateWallet input, CancellationToken ct)
    {
        Rules.Money(input.AvailableMinor); Rules.Money(input.BufferMinor); Rules.Money(input.PlannedSavingsMinor);
        Rules.Require(!(await store.List<Wallet>(ct: ct)).Any(), "PROFILE_EXISTS", "Your opening balance is already recorded.", 409);
        var wallet = new Wallet { UserId = user.Id, AvailableMinor = input.AvailableMinor, BufferMinor = input.BufferMinor, PlannedSavingsMinor = input.PlannedSavingsMinor };
        store.Add(wallet); Audit("WalletCreated", wallet.Id); return new(wallet.Id);
    }
    public async Task<MutationResult> UpdatePreferences(UpdateWalletPreferences input, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        Rules.Money(input.BufferMinor); Rules.Money(input.PlannedSavingsMinor);
        Rules.Require((input.Currency is null or "PHP") && (input.Timezone is null or "Asia/Manila"),
            "UNSUPPORTED_PREFERENCES", "Budgee currently supports PHP and Asia/Manila. Existing amounts and dates are unchanged.");
        var before = new { wallet.BufferMinor, wallet.PlannedSavingsMinor };
        wallet.BufferMinor = input.BufferMinor;
        wallet.PlannedSavingsMinor = input.PlannedSavingsMinor;
        store.Add(new AuditEvent
        {
            UserId = user.Id, Action = "WalletPreferencesUpdated", EntityId = wallet.Id,
            CreatedAt = clock.GetUtcNow(),
            DataJson = JsonSerializer.Serialize(new
            {
                before,
                after = new { wallet.BufferMinor, wallet.PlannedSavingsMinor }
            })
        });
        return new(wallet.Id);
    }
    public async Task<MutationResult> AdjustAvailableCash(AdjustAvailableCash input, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        Rules.Money(input.AvailableMinor);
        var reason = input.Reason?.Trim() ?? "";
        Rules.Require(reason.Length is >= 3 and <= 300, "INVALID_REASON", "Enter a reason of 3 to 300 characters.");
        Rules.Require(input.AvailableMinor != wallet.AvailableMinor, "NO_CHANGE", "The new available cash must be different from the current amount.");
        var previous = wallet.AvailableMinor;
        wallet.AvailableMinor = input.AvailableMinor;
        store.Add(new AuditEvent
        {
            UserId = user.Id, Action = "AvailableCashAdjusted", EntityId = wallet.Id,
            CreatedAt = clock.GetUtcNow(), Reason = reason,
            DataJson = JsonSerializer.Serialize(new { previousAvailableMinor = previous, newAvailableMinor = wallet.AvailableMinor })
        });
        return new(wallet.Id);
    }
    public async Task<MutationResult> CreateIncome(CreateIncome input, CancellationToken ct)
    {
        await Wallet(ct); var name = Rules.Name(input.Name); Rules.Money(input.AmountMinor, true); FutureDate(input.FirstOn);
        var seriesId = Guid.NewGuid();
        foreach (var date in Recurrence.Expand(input.FirstOn, input.Frequency, Today.AddDays(366)))
            store.Add(new IncomeEvent { UserId = user.Id, SourceId = seriesId, Name = name, AmountMinor = input.AmountMinor, ExpectedOn = date, AnchorOn = input.FirstOn, Frequency = input.Frequency });
        Audit("IncomeScheduled", seriesId); return new(seriesId);
    }
    public async Task<MutationResult> CreateExpense(CreateExpense input, CancellationToken ct)
    {
        await Wallet(ct); var name = Rules.Name(input.Name); Rules.Money(input.AmountMinor, true); FutureDate(input.FirstOn);
        var seriesId = Guid.NewGuid();
        foreach (var date in Recurrence.Expand(input.FirstOn, input.Frequency, Today.AddDays(366)))
            store.Add(new Obligation
            {
                UserId = user.Id,
                SeriesId = seriesId,
                Name = name,
                AmountMinor = input.AmountMinor,
                DueOn = date,
                Kind = input.Essential ? ObligationKind.EssentialExpense : ObligationKind.OtherExpense
            });
        Audit("ExpenseScheduled", seriesId); return new(seriesId);
    }
    public async Task<MutationResult> CreateDebt(CreateDebt input, CancellationToken ct)
    {
        await Wallet(ct); var name = Rules.Name(input.Name); Rules.Money(input.BalanceMinor, true); Rules.Money(input.MinimumMinor, true); FutureDate(input.DueOn);
        Rules.Require(input.MinimumMinor <= input.BalanceMinor && input.AnnualRateBps >= 0 && input.AnnualRateBps <= 100_000,
            "INVALID_DEBT", "Check the balance, minimum payment, and annual interest rate.");
        var debt = new Debt { UserId = user.Id, Name = name, BalanceMinor = input.BalanceMinor, MinimumMinor = input.MinimumMinor, AnnualRateBps = input.AnnualRateBps };
        store.Add(debt);
        store.Add(new Obligation { UserId = user.Id, SeriesId = Guid.NewGuid(), DebtId = debt.Id, Name = name, Kind = ObligationKind.DebtMinimum, AmountMinor = input.MinimumMinor, DueOn = input.DueOn });
        Audit("DebtCreated", debt.Id); return new(debt.Id);
    }
    public async Task<MutationResult> ConfirmIncome(Guid id, ReceiveIncome input, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        var income = await store.Find<IncomeEvent>(id, ct) ?? throw Missing();
        Rules.Require(income.ConfirmedAt is null, "ALREADY_CONFIRMED", "This income is already confirmed.", 409);
        Rules.Require(income.CancelledAt is null, "INCOME_CANCELLED", "Cancelled income cannot be received.", 409);
        var actual = Rules.Money(input.ActualAmountMinor ?? income.AmountMinor, true);
        var receivedOn = input.ReceivedOn ?? Today;
        Rules.Require(receivedOn <= Today && receivedOn >= income.ExpectedOn.AddDays(-366), "INVALID_DATE", "Choose a valid actual receipt date.");
        wallet.AvailableMinor = Rules.Money(checked(wallet.AvailableMinor + actual));
        income.ActualAmountMinor = actual; income.ReceivedOn = receivedOn; income.ConfirmedAt = clock.GetUtcNow();
        Audit("IncomeConfirmed", id); return new(id);
    }
    public async Task<MutationResult> EditIncomeSource(Guid sourceId, EditIncomeSource input, CancellationToken ct)
    {
        var events = await store.List<IncomeEvent>(i => i.SourceId == sourceId, ct);
        Rules.Require(events.Count > 0, "NOT_FOUND", "Income source not found.", 404);
        var future = events.Where(i => i.ConfirmedAt is null && i.CancelledAt is null && i.ExpectedOn >= Today).ToList();
        Rules.Require(future.Count > 0, "NO_FUTURE_EVENTS", "This source has no future expected events to edit.", 409);
        var name = Rules.Name(input.Name); Rules.Money(input.AmountMinor, true);
        foreach (var item in future) { item.Name = name; item.AmountMinor = input.AmountMinor; item.SourceActive = input.Active; }
        if (!input.Active) foreach (var item in future) item.CancelledAt = clock.GetUtcNow();
        Audit(input.Active ? "IncomeSourceEdited" : "IncomeSourceCancelled", sourceId); return new(sourceId);
    }
    public async Task<MutationResult> EditIncomeEvent(Guid id, EditIncomeEvent input, CancellationToken ct)
    {
        var item = await store.Find<IncomeEvent>(id, ct) ?? throw Missing();
        Rules.Require(item.ConfirmedAt is null && item.CancelledAt is null && item.ExpectedOn >= Today, "IMMUTABLE_INCOME", "Only future, unconfirmed income can be edited.", 409);
        Rules.Money(input.AmountMinor, true); FutureDate(input.ExpectedOn);
        var duplicate = await store.List<IncomeEvent>(i => i.SourceId == item.SourceId && i.ExpectedOn == input.ExpectedOn && i.Id != id, ct);
        Rules.Require(duplicate.Count == 0, "DUPLICATE_INCOME_DATE", "This source already has an event on that date.", 409);
        item.AmountMinor = input.AmountMinor; item.ExpectedOn = input.ExpectedOn; Audit("IncomeEventEdited", id); return new(id);
    }
    public async Task<MutationResult> CancelIncomeEvent(Guid id, CancellationToken ct)
    {
        var item = await store.Find<IncomeEvent>(id, ct) ?? throw Missing();
        Rules.Require(item.ConfirmedAt is null && item.CancelledAt is null && item.ExpectedOn >= Today, "IMMUTABLE_INCOME", "Only future, unconfirmed income can be cancelled.", 409);
        item.CancelledAt = clock.GetUtcNow(); Audit("IncomeEventCancelled", id); return new(id);
    }
    public async Task<MutationResult> ExtendIncomeSource(Guid sourceId, CancellationToken ct)
    {
        var events = await store.List<IncomeEvent>(i => i.SourceId == sourceId, ct);
        Rules.Require(events.Count > 0, "NOT_FOUND", "Income source not found.", 404);
        var source = events[0];
        var frequency = source.Frequency == Frequency.Once
            ? Recurrence.Infer(source.AnchorOn, events.Select(i => i.ExpectedOn).ToList())
            : source.Frequency;
        Rules.Require(source.SourceActive && frequency != Frequency.Once, "SOURCE_INACTIVE", "This source is inactive or irregular and cannot be extended.", 409);
        foreach (var item in events) { item.AnchorOn = source.AnchorOn; item.Frequency = frequency; }
        var horizon = Today.AddDays(366); var existing = events.Select(i => i.ExpectedOn).ToHashSet();
        foreach (var date in Recurrence.Expand(source.AnchorOn, frequency, horizon).Where(d => d > events.Max(i => i.ExpectedOn) && !existing.Contains(d)))
            store.Add(new IncomeEvent { UserId = user.Id, SourceId = sourceId, Name = source.Name, AmountMinor = source.AmountMinor, ExpectedOn = date, AnchorOn = source.AnchorOn, Frequency = frequency });
        Audit("IncomeHorizonExtended", sourceId); return new(sourceId);
    }
    public async Task<MutationResult> Pay(Guid id, ConfirmPayment input, CancellationToken ct)
    {
        var wallet = await Wallet(ct); Rules.Money(input.AmountMinor, true);
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(input.AmountMinor <= item.RemainingMinor, "OVERPAYMENT", "Payment exceeds the remaining scheduled amount.", 409);
        Rules.Require(input.AmountMinor <= wallet.AvailableMinor, "INSUFFICIENT_CASH", "Payment exceeds your confirmed available money.", 409);
        if (item.DebtId is { } debtId)
        {
            var debt = await store.Find<Debt>(debtId, ct) ?? throw Missing();
            Rules.Require(input.AmountMinor <= debt.BalanceMinor, "OVERPAYMENT", "Payment exceeds the recorded debt balance.", 409);
            // MVP records a user-entered balance reduction. Interest accrual is not inferred.
            debt.BalanceMinor -= input.AmountMinor;
        }
        wallet.AvailableMinor -= input.AmountMinor; item.PaidMinor += input.AmountMinor;
        item.ReservedMinor = Math.Max(0, item.ReservedMinor - input.AmountMinor);
        var payment = new Payment { UserId = user.Id, ObligationId = id, AmountMinor = input.AmountMinor, ConfirmedAt = clock.GetUtcNow() };
        store.Add(payment); Audit("PaymentConfirmed", payment.Id); return new(payment.Id);
    }
    public async Task<MutationResult> Reserve(Guid id, SetReservation input, CancellationToken ct)
    {
        var wallet = await Wallet(ct); Rules.Money(input.AmountMinor);
        var item = await store.Find<Obligation>(id, ct) ?? throw Missing();
        Rules.Require(input.AmountMinor <= item.RemainingMinor, "EXCESS_RESERVATION", "Reservation exceeds the unpaid amount.", 409);
        var totalOthers = (await store.List<Obligation>(o => o.Id != id, ct)).Sum(o => o.ReservedMinor);
        Rules.Require(checked(totalOthers + input.AmountMinor) <= wallet.AvailableMinor, "INSUFFICIENT_CASH", "Reservations exceed confirmed cash.", 409);
        item.ReservedMinor = input.AmountMinor; Audit("ReservationUpdated", id); return new(id);
    }
    public async Task<ForecastResult> Forecast(DateOnly end, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        return Domain.Planning.Forecast.Calculate(new(wallet.AvailableMinor, wallet.BufferMinor, wallet.PlannedSavingsMinor, Today, end,
            await store.List<IncomeEvent>(i => i.ConfirmedAt == null && i.CancelledAt == null && i.ExpectedOn >= Today && i.ExpectedOn <= end, ct),
            await store.List<Obligation>(o => (o.DueOn <= end || o.ReservedMinor > 0) && o.PaidMinor < o.AmountMinor, ct)));
    }
    private static RuleViolation Missing() => new("NOT_FOUND", "Record not found.", 404);
}
