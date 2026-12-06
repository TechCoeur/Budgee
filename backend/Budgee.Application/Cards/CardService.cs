using Budgee.Application.Planning;
using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Cards;
using Budgee.Domain.Identity;
using Budgee.Domain.Obligations;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;

namespace Budgee.Application.Cards;

public sealed record SaveCard(string Name, string Institution, string? LastFour, CardKind Kind,
    Guid? DebtId, CardPeriod Period, int? CutoffDay, int? DueDay, long CapMinor,
    int WarningPercent = 80, bool AlertsEnabled = true, long? CreditLimitMinor = null);
public sealed record AddCardEntry(CardEntryKind Kind, long AmountMinor, DateOnly ActualOn,
    string? Note = null, Guid? OriginalEntryId = null, Guid? PaymentId = null,
    string? Merchant = null, string? ItemReference = null,
    CardPaymentPlan PaymentPlan = CardPaymentPlan.OneTime, int? InstallmentMonths = null,
    long? ExpectedInterestMinor = null, int? ExpectedInterestRateBps = null,
    ApprovalSlip? ApprovalSlip = null);
public sealed record ApprovalSlip(string FileName, string ContentType, byte[] Data);
public sealed record CorrectCardEntry(string Reason);
public sealed record CardSummary(Card Card, DateOnly PeriodStart, DateOnly PeriodEnd,
    long SpentMinor, long RemainingMinor, long? OutstandingMinor, long? AvailableCreditMinor,
    long? RecordedCashMinor, long? SafeToSpendMinor, string Warning, DateTimeOffset LastUpdatedAt,
    DateOnly? NextPaymentDueOn);

public sealed class CardService(IBudgetStore store, ICurrentUser user, TimeProvider clock, BudgetService budget)
{
    private DateOnly Today => budget.Today;
    private void Audit(string action, Guid id) => store.Add(new AuditEvent
        { UserId = user.Id, Action = action, EntityId = id, CreatedAt = clock.GetUtcNow() });

    private async Task<Card> Get(Guid id, CancellationToken ct) =>
        await store.Find<Card>(id, ct) ?? throw new RuleViolation("NOT_FOUND", "Card not found.", 404);

    private static void Validate(SaveCard input, bool requireLinkedDebt = false)
    {
        Rules.Name(input.Name); Rules.Name(input.Institution); Rules.Money(input.CapMinor, true);
        Rules.Require(Enum.IsDefined(input.Kind) && Enum.IsDefined(input.Period) &&
            input.WarningPercent is >= 1 and <= 99, "INVALID_CARD", "Check the card type and warning threshold.");
        Rules.Require(input.LastFour is null || input.LastFour.Length == 4 && input.LastFour.All(char.IsAsciiDigit),
            "INVALID_CARD", "Enter only the card's last four digits.");
        Rules.Require(input.Kind == CardKind.Credit
            ? input.CreditLimitMinor is null || input.CreditLimitMinor > 0 && input.CreditLimitMinor <= Rules.MaximumAmount
            : input.CreditLimitMinor is null,
            "INVALID_CARD", "Credit limit must be positive when known, and only applies to credit cards.");
        Rules.Require(input.Kind == CardKind.Credit
            ? (!requireLinkedDebt || input.DebtId is not null) && input.Period == CardPeriod.StatementCycle &&
              input.CutoffDay is >= 1 and <= 31 && input.DueDay is >= 1 and <= 31
            : input.DebtId is null && input.Period is CardPeriod.Weekly or CardPeriod.Monthly &&
              input.CutoffDay is null && input.DueDay is null,
            "INVALID_CARD", "Credit cards need a linked debt, cutoff and due day; debit cards use a weekly or monthly budget.");
    }

    public async Task<Card> Create(SaveCard input, CancellationToken ct)
    {
        await budget.Wallet(ct);
        Validate(input);
        var debtId = input.DebtId;
        if (debtId is { } existingDebtId)
        {
            var debt = await store.Find<Debt>(existingDebtId, ct);
            Rules.Require(debt is not null && (debt.Type.Equals("CreditCard", StringComparison.OrdinalIgnoreCase) ||
                debt.Type.Equals("Credit card", StringComparison.OrdinalIgnoreCase)),
                "INVALID_DEBT", "Link an existing credit card debt.", 409);
            Rules.Require(!(await store.List<Card>(x => x.DebtId == existingDebtId, ct)).Any(),
                "CARD_ALREADY_LINKED", "This credit card debt is already linked.", 409);
        }
        else if (input.Kind == CardKind.Credit)
        {
            // The card is the entry point. A zero-balance debt has no payment obligation yet;
            // confirmed purchases update its balance and a schedule can be added in Finance.
            var due = new DateOnly(Today.Year, Today.Month, Math.Min(input.DueDay!.Value,
                DateTime.DaysInMonth(Today.Year, Today.Month)));
            if (due < Today)
            {
                var nextMonth = new DateOnly(Today.Year, Today.Month, 1).AddMonths(1);
                due = new DateOnly(nextMonth.Year, nextMonth.Month, Math.Min(input.DueDay.Value,
                    DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month)));
            }
            var debt = new Debt { UserId = user.Id, Name = input.Name.Trim(), Type = "CreditCard",
                BalanceMinor = 0, MinimumMinor = 0, NextDueOn = due, Frequency = Frequency.Once };
            store.Add(debt); Audit("DebtCreated", debt.Id);
            debtId = debt.Id;
        }
        var card = new Card { UserId = user.Id, Name = input.Name.Trim(), Institution = input.Institution.Trim(),
            LastFour = input.LastFour, Kind = input.Kind, DebtId = debtId, Period = input.Period,
            CutoffDay = input.CutoffDay, DueDay = input.DueDay, CapMinor = input.CapMinor,
            CreditLimitMinor = input.CreditLimitMinor,
            WarningPercent = input.WarningPercent, AlertsEnabled = input.AlertsEnabled, UpdatedAt = clock.GetUtcNow() };
        store.Add(card); Audit("CardCreated", card.Id);
        return card;
    }

    public async Task<Card> Edit(Guid id, SaveCard input, CancellationToken ct)
    {
        Validate(input, requireLinkedDebt: true);
        var card = await Get(id, ct);
        Rules.Require(input.Kind == card.Kind && input.DebtId == card.DebtId,
            "CARD_IDENTITY_FIXED", "Card type and linked debt cannot change after setup.", 409);
        card.Name = input.Name.Trim(); card.Institution = input.Institution.Trim(); card.LastFour = input.LastFour;
        card.Period = input.Period; card.CutoffDay = input.CutoffDay; card.DueDay = input.DueDay;
        card.CapMinor = input.CapMinor; card.CreditLimitMinor = input.CreditLimitMinor; card.WarningPercent = input.WarningPercent;
        card.AlertsEnabled = input.AlertsEnabled; card.UpdatedAt = clock.GetUtcNow();
        Audit("CardSettingsChanged", id); return card;
    }

    private static long Impact(CardKind card, CardEntryKind kind, long amount) => kind switch
    {
        CardEntryKind.Purchase or CardEntryKind.DebitWithdrawal or CardEntryKind.ExistingBalance => amount,
        CardEntryKind.Refund or CardEntryKind.DebitDeposit => -amount,
        _ => 0
    };

    public const string DueCategory = BudgetService.CardDueCategory;

    // First payment due date after the statement that closes on `cutoff`.
    public static DateOnly StatementDue(Card card, DateOnly cutoff)
    {
        DateOnly Due(DateOnly month) => new(month.Year, month.Month,
            Math.Min(card.DueDay!.Value, DateTime.DaysInMonth(month.Year, month.Month)));
        var month = new DateOnly(cutoff.Year, cutoff.Month, 1);
        return Due(month) > cutoff ? Due(month) : Due(month.AddMonths(1));
    }

    // Card dues for one credit purchase: one statement payment, or monthly installments
    // that include the expected interest. Each purchase keeps its own series so that a
    // refund or correction changes only that purchase's unpaid dues.
    // An existing balance is already billed or revolving, so its first due is the card's next due day
    // on or after the balance date rather than the due after the next statement.
    public static DateOnly NextDue(Card card, DateOnly on)
    {
        DateOnly Due(DateOnly month) => new(month.Year, month.Month,
            Math.Min(card.DueDay!.Value, DateTime.DaysInMonth(month.Year, month.Month)));
        var month = new DateOnly(on.Year, on.Month, 1);
        return Due(month) >= on ? Due(month) : Due(month.AddMonths(1));
    }

    public static List<(DateOnly DueOn, long AmountMinor, string Label)> PlanDues(Card card, CardEntry entry)
    {
        var firstDue = entry.Kind == CardEntryKind.ExistingBalance
            ? NextDue(card, entry.ActualOn)
            : StatementDue(card, Window(card, entry.ActualOn).End);
        if (entry.PaymentPlan != CardPaymentPlan.Installments)
            return [(firstDue, entry.AmountMinor, "statement")];
        var months = entry.InstallmentMonths!.Value;
        // A rate is a monthly add-on rate on the original purchase, as card installment plans quote it.
        var interest = entry.ExpectedInterestMinor ??
            (entry.ExpectedInterestRateBps is { } bps ? (checked(entry.AmountMinor * bps * months) + 5_000) / 10_000 : 0);
        var total = checked(entry.AmountMinor + interest);
        var each = total / months;
        var firstMonth = new DateOnly(firstDue.Year, firstDue.Month, 1);
        return Enumerable.Range(0, months).Select(i =>
        {
            var month = firstMonth.AddMonths(i);
            var due = new DateOnly(month.Year, month.Month,
                Math.Min(card.DueDay!.Value, DateTime.DaysInMonth(month.Year, month.Month)));
            return (due, i == 0 ? each + total % months : each, $"{i + 1}/{months}");
        }).ToList();
    }

    private static string DueName(Card card, CardEntry entry, string label)
    {
        var what = entry.Kind == CardEntryKind.ExistingBalance ? "existing balance"
            : string.IsNullOrWhiteSpace(entry.Merchant) ? "purchase" : entry.Merchant.Trim();
        var name = $"{card.Name}: {what} ({label})";
        return name.Length <= 100 ? name : name[..100];
    }

    private void AddDues(Card card, CardEntry entry)
    {
        // Dues already past were settled outside Budgee or belong to an old statement;
        // only future (or today's) dues are scheduled so the plan is not flooded with overdue items.
        foreach (var (dueOn, amount, label) in PlanDues(card, entry).Where(x => x.DueOn >= Today && x.AmountMinor > 0))
            store.Add(new Obligation { UserId = user.Id, SeriesId = entry.Id, DebtId = card.DebtId,
                Name = DueName(card, entry, label), Kind = ObligationKind.DebtMinimum, AmountMinor = amount,
                DueOn = dueOn, Category = DueCategory });
    }

    // Remove `amount` from a purchase's unpaid dues, latest first.
    private async Task ReduceDues(Guid purchaseId, long amount, CancellationToken ct)
    {
        var dues = (await store.List<Obligation>(o => o.SeriesId == purchaseId && !o.IsCancelled, ct))
            .Where(o => o.RemainingMinor > 0).OrderByDescending(o => o.DueOn).ToList();
        foreach (var due in dues)
        {
            if (amount == 0) break;
            var cut = Math.Min(amount, due.RemainingMinor);
            Rules.Require(due.AmountMinor - cut - due.PaidMinor >= due.ReservedMinor, "PROTECTED_DUE",
                "Release the reservation on this card's upcoming payment first.", 409);
            if (cut == due.AmountMinor) due.IsCancelled = true; else due.AmountMinor -= cut;
            amount -= cut;
        }
    }

    // Put `amount` back on a purchase's next unpaid due (after a refund is corrected).
    private async Task RestoreDues(Card card, CardEntry purchase, long amount, CancellationToken ct)
    {
        var series = await store.List<Obligation>(o => o.SeriesId == purchase.Id, ct);
        var next = series.Where(o => !o.IsCancelled && o.DueOn >= Today).OrderBy(o => o.DueOn).FirstOrDefault();
        if (next is not null) { next.AmountMinor = Rules.Money(checked(next.AmountMinor + amount), true); return; }
        var dueOn = StatementDue(card, Window(card, Today).End);
        var existing = series.FirstOrDefault(o => o.DueOn == dueOn);
        if (existing is not null)
        {
            existing.AmountMinor = existing.IsCancelled ? existing.PaidMinor + amount : existing.AmountMinor + amount;
            existing.IsCancelled = false;
            return;
        }
        store.Add(new Obligation { UserId = user.Id, SeriesId = purchase.Id, DebtId = card.DebtId,
            Name = DueName(card, purchase, "statement"), Kind = ObligationKind.DebtMinimum, AmountMinor = amount,
            DueOn = dueOn, Category = DueCategory });
    }

    public async Task<CardEntry> Add(Guid id, AddCardEntry input, CancellationToken ct)
    {
        var card = await Get(id, ct);
        Rules.Money(input.AmountMinor, true);
        Rules.Require(input.ActualOn <= Today && input.ActualOn >= Today.AddYears(-2),
            "INVALID_DATE", "Enter a transaction date within the past two years.");
        Rules.Require(input.Note is null || input.Note.Length <= 300, "INVALID_NOTE", "Keep the note within 300 characters.");
        Rules.Require(input.Merchant is null || input.Merchant.Trim().Length is >= 1 and <= 100,
            "INVALID_MERCHANT", "Keep the merchant within 100 characters.");
        Rules.Require(input.ItemReference is null || input.ItemReference.Trim().Length is >= 1 and <= 100,
            "INVALID_REFERENCE", "Keep the item or receipt reference within 100 characters.");
        Rules.Require(Enum.IsDefined(input.PaymentPlan), "INVALID_TERMS", "Choose one-time or installment terms.");
        Rules.Require(input.ExpectedInterestMinor is null || input.ExpectedInterestMinor is >= 0 and <= Rules.MaximumAmount,
            "INVALID_INTEREST", "Enter a valid total interest amount.");
        Rules.Require(input.ExpectedInterestRateBps is null || input.ExpectedInterestRateBps is >= 0 and <= 10_000,
            "INVALID_INTEREST", "Enter an interest rate from 0 to 100%. ");
        Rules.Require(input.ExpectedInterestMinor is null || input.ExpectedInterestRateBps is null,
            "INVALID_INTEREST", "Choose an interest amount or a rate, not both.");
        Rules.Require(input.Kind is CardEntryKind.Purchase or CardEntryKind.ExistingBalance
            ? input.PaymentPlan == CardPaymentPlan.OneTime
                ? input.InstallmentMonths is null && input.ExpectedInterestMinor is null && input.ExpectedInterestRateBps is null
                : card.Kind == CardKind.Credit && input.InstallmentMonths is >= 2 and <= 60
            : input.PaymentPlan == CardPaymentPlan.OneTime && input.InstallmentMonths is null &&
              input.ExpectedInterestMinor is null && input.ExpectedInterestRateBps is null &&
              input.Merchant is null && input.ItemReference is null && input.ApprovalSlip is null,
            "INVALID_TERMS", "Installments need a credit purchase and a term of 2 to 60 months.");
        Rules.Require(input.Kind != CardEntryKind.ExistingBalance ||
            input.Merchant is null && input.ItemReference is null && input.ApprovalSlip is null,
            "INVALID_ENTRY", "An existing balance has no merchant, reference or approval slip.");
        byte[]? slipData = input.ApprovalSlip?.Data;
        if (input.ApprovalSlip is { } slip)
        {
            Rules.Require(card.Kind == CardKind.Credit && input.Kind == CardEntryKind.Purchase &&
                slipData is { Length: >= 1 and <= 2_000_000 } &&
                slip.FileName.Trim().Length is >= 1 and <= 100 &&
                (slip.ContentType == "image/jpeg" && slipData.Length >= 3 &&
                    slipData[0] == 0xFF && slipData[1] == 0xD8 && slipData[2] == 0xFF ||
                 slip.ContentType == "image/png" && slipData.Length >= 8 &&
                    slipData.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })),
                "INVALID_SLIP", "Choose a JPEG or PNG approval slip under 2 MB.");
        }
        Rules.Require(card.Kind == CardKind.Credit
                ? input.Kind is CardEntryKind.Purchase or CardEntryKind.Refund or CardEntryKind.CreditPayment or CardEntryKind.ExistingBalance
                : input.Kind is CardEntryKind.Purchase or CardEntryKind.Refund or CardEntryKind.DebitWithdrawal or CardEntryKind.DebitDeposit,
            "INVALID_ENTRY", "Choose an entry type available for this card.");
        CardEntry? original = null;
        if (input.Kind == CardEntryKind.Refund)
        {
            original = input.OriginalEntryId is { } originalId ? await store.Find<CardEntry>(originalId, ct) : null;
            Rules.Require(original is not null && original.CardId == id && original.Kind == CardEntryKind.Purchase &&
                original.PaymentId is null &&
                !(await store.List<CardEntry>(x => x.OriginalEntryId == original.Id && x.Kind == CardEntryKind.Correction, ct)).Any(),
                "INVALID_REFUND", "Choose an active purchase without a linked expense payment to refund. Correct linked payments in the expense flow.", 409);
            var refunds = await store.List<CardEntry>(x => x.OriginalEntryId == original!.Id && x.Kind == CardEntryKind.Refund, ct);
            var reversed = await store.List<CardEntry>(x => x.CardId == id && x.Kind == CardEntryKind.Correction, ct);
            Rules.Require(input.AmountMinor <= original!.AmountMinor -
                refunds.Where(x => !reversed.Any(y => y.OriginalEntryId == x.Id)).Sum(x => x.AmountMinor),
                "EXCESS_REFUND", "Refunds cannot exceed the purchase.", 409);
        }
        else Rules.Require(input.OriginalEntryId is null, "INVALID_ENTRY", "Only a refund links to a purchase.");

        if (input.Kind == CardEntryKind.CreditPayment || card.Kind == CardKind.Debit &&
            input.Kind == CardEntryKind.Purchase && input.PaymentId is not null)
        {
            var payment = input.PaymentId is { } paymentId ? await store.Find<Payment>(paymentId, ct) : null;
            var obligation = payment is null ? null : await store.Find<Obligation>(payment.ObligationId, ct);
            Rules.Require(payment is not null && obligation is not null &&
                (card.Kind == CardKind.Credit ? obligation.DebtId == card.DebtId : obligation.DebtId is null) &&
                payment.AmountMinor == input.AmountMinor && payment.ActualOn == input.ActualOn &&
                !(await store.List<CardEntry>(x => x.PaymentId == payment.Id, ct)).Any(),
                "INVALID_PAYMENT", "Link an existing confirmed payment for this card once.", 409);
        }
        else Rules.Require(input.PaymentId is null, "INVALID_ENTRY", "Only a credit payment or matched debit purchase links to a confirmed payment.");

        var wallet = await budget.Wallet(ct);
        var impact = Impact(card.Kind, input.Kind, input.AmountMinor);
        if (card.Kind == CardKind.Credit)
        {
            var debt = await store.Find<Debt>(card.DebtId!.Value, ct) ?? throw new RuleViolation("NOT_FOUND", "Debt not found.", 404);
            debt.BalanceMinor = Rules.Money(checked(debt.BalanceMinor + impact));
        }
        else if (input.PaymentId is null) wallet.AvailableMinor = Rules.Ledger(checked(wallet.AvailableMinor - impact));
        var entry = new CardEntry { UserId = user.Id, CardId = id, Kind = input.Kind,
            AmountMinor = input.AmountMinor, ActualOn = input.ActualOn, Note = input.Note?.Trim() ?? "",
            Merchant = input.Merchant?.Trim(), ItemReference = input.ItemReference?.Trim(),
            PaymentPlan = input.PaymentPlan, InstallmentMonths = input.InstallmentMonths,
            ExpectedInterestMinor = input.ExpectedInterestMinor, ExpectedInterestRateBps = input.ExpectedInterestRateBps,
            HasApprovalSlip = slipData is not null,
            OriginalEntryId = original?.Id, PaymentId = input.PaymentId, ConfirmedAt = clock.GetUtcNow() };
        store.Add(entry); card.UpdatedAt = clock.GetUtcNow(); Audit("CardEntryRecorded", entry.Id);
        if (card.Kind == CardKind.Credit && input.Kind is CardEntryKind.Purchase or CardEntryKind.ExistingBalance) AddDues(card, entry);
        else if (card.Kind == CardKind.Credit && input.Kind == CardEntryKind.Refund) await ReduceDues(original!.Id, input.AmountMinor, ct);
        if (slipData is not null) store.Add(new CardEntryAttachment { UserId = user.Id, CardEntryId = entry.Id,
            FileName = input.ApprovalSlip!.FileName.Trim(), ContentType = input.ApprovalSlip.ContentType, Data = slipData });
        return entry;
    }

    public async Task<CardEntryAttachment> Attachment(Guid entryId, CancellationToken ct)
    {
        var entry = await store.Find<CardEntry>(entryId, ct);
        Rules.Require(entry is not null, "NOT_FOUND", "Approval slip not found.", 404);
        var attachment = (await store.List<CardEntryAttachment>(x => x.CardEntryId == entryId, ct)).SingleOrDefault();
        Rules.Require(attachment is not null, "NOT_FOUND", "Approval slip not found.", 404);
        return attachment!;
    }

    public async Task<CardEntry> Correct(Guid entryId, CorrectCardEntry input, CancellationToken ct)
    {
        var entry = await store.Find<CardEntry>(entryId, ct) ?? throw new RuleViolation("NOT_FOUND", "Entry not found.", 404);
        Rules.Require(entry.Kind != CardEntryKind.Correction && entry.Kind != CardEntryKind.CreditPayment,
            "INVALID_CORRECTION", "Correct a card purchase or cash entry; correct confirmed payments in the debt flow.", 409);
        Rules.Require(entry.PaymentId is null, "LINKED_PAYMENT", "Correct a linked payment in its original expense flow.", 409);
        var reason = Rules.Name(input.Reason);
        Rules.Require(!(await store.List<CardEntry>(x => x.OriginalEntryId == entryId && x.Kind == CardEntryKind.Correction, ct)).Any(),
            "ALREADY_CORRECTED", "This entry was already corrected.", 409);
        if (entry.Kind == CardEntryKind.Purchase)
        {
            var refunds = await store.List<CardEntry>(x => x.OriginalEntryId == entryId && x.Kind == CardEntryKind.Refund, ct);
            var corrections = await store.List<CardEntry>(x => x.CardId == entry.CardId && x.Kind == CardEntryKind.Correction, ct);
            Rules.Require(refunds.All(x => corrections.Any(y => y.OriginalEntryId == x.Id)),
                "REFUND_EXISTS", "Correct linked refunds before reversing this purchase.", 409);
        }
        var card = await Get(entry.CardId, ct);
        if (card.Kind == CardKind.Credit && entry.Kind is CardEntryKind.Purchase or CardEntryKind.ExistingBalance)
        {
            var dues = await store.List<Obligation>(o => o.SeriesId == entryId && !o.IsCancelled, ct);
            Rules.Require(dues.All(o => o.PaidMinor == 0), "DUES_PAID",
                "A payment was already confirmed for this entry. Correct that payment first.", 409);
            Rules.Require(dues.All(o => o.ReservedMinor == 0), "PROTECTED_DUE",
                "Release the reservation on this card's upcoming payment first.", 409);
            foreach (var due in dues) due.IsCancelled = true;
        }
        else if (card.Kind == CardKind.Credit && entry.Kind == CardEntryKind.Refund && entry.OriginalEntryId is { } purchaseId)
            await RestoreDues(card, await store.Find<CardEntry>(purchaseId, ct) ?? throw new RuleViolation("NOT_FOUND", "Entry not found.", 404), entry.AmountMinor, ct);
        var impact = Impact(card.Kind, entry.Kind, entry.AmountMinor);
        if (card.Kind == CardKind.Credit)
        {
            var debt = await store.Find<Debt>(card.DebtId!.Value, ct) ?? throw new RuleViolation("NOT_FOUND", "Debt not found.", 404);
            debt.BalanceMinor = Rules.Money(checked(debt.BalanceMinor - impact));
        }
        else if (entry.PaymentId is null)
        {
            var wallet = await budget.Wallet(ct);
            wallet.AvailableMinor = Rules.Ledger(checked(wallet.AvailableMinor + impact));
        }
        var correction = new CardEntry { UserId = user.Id, CardId = card.Id, Kind = CardEntryKind.Correction,
            OriginalEntryId = entryId, AmountMinor = entry.AmountMinor, ActualOn = Today,
            Note = reason, ConfirmedAt = clock.GetUtcNow() };
        store.Add(correction); card.UpdatedAt = clock.GetUtcNow(); Audit("CardEntryCorrected", correction.Id);
        return correction;
    }

    public static (DateOnly Start, DateOnly End) Window(Card card, DateOnly on)
    {
        if (card.Period == CardPeriod.Weekly)
        {
            var start = on.AddDays(-((int)on.DayOfWeek + 6) % 7);
            return (start, start.AddDays(6));
        }
        if (card.Period == CardPeriod.Monthly)
            return (new(on.Year, on.Month, 1), new(on.Year, on.Month, DateTime.DaysInMonth(on.Year, on.Month)));
        DateOnly Cutoff(DateOnly month) => new(month.Year, month.Month,
            Math.Min(card.CutoffDay!.Value, DateTime.DaysInMonth(month.Year, month.Month)));
        var thisMonth = new DateOnly(on.Year, on.Month, 1);
        var end = on <= Cutoff(thisMonth) ? Cutoff(thisMonth) : Cutoff(thisMonth.AddMonths(1));
        var previous = Cutoff(new DateOnly(end.Year, end.Month, 1).AddMonths(-1));
        return (previous.AddDays(1), end);
    }

    public async Task<List<CardSummary>> Summaries(CancellationToken ct)
    {
        var cards = await store.List<Card>(ct: ct);
        var entries = await store.List<CardEntry>(ct: ct);
        var paymentCorrections = await store.List<PaymentCorrection>(ct: ct);
        var corrected = entries.Where(x => x.Kind == CardEntryKind.Correction).Select(x => x.OriginalEntryId).ToHashSet();
        var wallet = await budget.Wallet(ct);
        var forecast = await budget.Forecast(Today.AddDays(30), ct);
        var result = new List<CardSummary>();
        foreach (var card in cards.OrderBy(x => x.Name))
        {
            var (start, end) = Window(card, Today);
            var spent = entries.Where(x => x.CardId == card.Id && !corrected.Contains(x.Id))
                .Where(x => x.Kind is CardEntryKind.Purchase or CardEntryKind.Refund)
                .Where(x => {
                    var attribution = x.Kind == CardEntryKind.Refund && x.OriginalEntryId is { } original
                        ? entries.First(y => y.Id == original).ActualOn : x.ActualOn;
                    return attribution >= start && attribution <= end;
                }).Sum(x => x.Kind == CardEntryKind.Purchase
                    ? x.AmountMinor - (x.PaymentId is { } paymentId
                        ? paymentCorrections.Where(c => c.OriginalPaymentId == paymentId).Sum(c => c.AmountMinor) : 0)
                    : -x.AmountMinor);
            var remaining = Math.Max(0, card.CapMinor - spent);
            var warning = spent >= card.CapMinor ? "limit" :
                card.AlertsEnabled && spent * 100m >= card.CapMinor * card.WarningPercent ? "near" : "ok";
            var debt = card.DebtId is { } debtId ? await store.Find<Debt>(debtId, ct) : null;
            var due = card.DebtId is { } linkedDebt
                ? (await store.List<Obligation>(o => o.DebtId == linkedDebt && !o.IsCancelled && o.PaidMinor < o.AmountMinor, ct))
                    .Where(o => o.DueOn >= Today).OrderBy(o => o.DueOn).Select(o => (DateOnly?)o.DueOn).FirstOrDefault()
                : null;
            result.Add(new(card, start, end, spent, remaining, debt?.BalanceMinor,
                card.CreditLimitMinor is { } limit && debt is not null ? Math.Max(0, limit - debt.BalanceMinor) : null,
                card.Kind == CardKind.Debit ? wallet.AvailableMinor : null,
                card.Kind == CardKind.Debit ? forecast.SafeToSpendMinor : null, warning, card.UpdatedAt, due));
        }
        return result;
    }
}
