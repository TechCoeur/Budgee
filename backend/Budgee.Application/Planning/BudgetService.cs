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
            store.Add(new IncomeEvent { UserId = user.Id, SourceId = seriesId, Name = name, AmountMinor = input.AmountMinor, ExpectedOn = date });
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
    public async Task<MutationResult> ConfirmIncome(Guid id, CancellationToken ct)
    {
        var wallet = await Wallet(ct);
        var income = await store.Find<IncomeEvent>(id, ct) ?? throw Missing();
        Rules.Require(income.ConfirmedAt is null, "ALREADY_CONFIRMED", "This income is already confirmed.", 409);
        wallet.AvailableMinor = Rules.Money(checked(wallet.AvailableMinor + income.AmountMinor));
        income.ConfirmedAt = clock.GetUtcNow(); Audit("IncomeConfirmed", id); return new(id);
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
            await store.List<IncomeEvent>(i => i.ConfirmedAt == null && i.ExpectedOn >= Today && i.ExpectedOn <= end, ct),
            await store.List<Obligation>(o => (o.DueOn <= end || o.ReservedMinor > 0) && o.PaidMinor < o.AmountMinor, ct)));
    }
    private static RuleViolation Missing() => new("NOT_FOUND", "Record not found.", 404);
}
