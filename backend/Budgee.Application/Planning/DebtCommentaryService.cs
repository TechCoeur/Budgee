using System.Globalization;
using System.Text.Json;
using Budgee.Application.Shared;
using Budgee.Domain.Ai;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
namespace Budgee.Application.Planning;

// BG-57: optional, consent-gated AI commentary on the deterministic debt payment report (BG-56).
// The deterministic report never depends on this. Nothing is sent to the AI provider unless the
// provider is configured and the user has accepted the current consent wording. Only report figures
// are sent: no names, ids, reference numbers, receipts or free-text reasons. Commentary is generated
// on demand and never stored.

public sealed record AiTextResult(string? Text, string Model, bool Refused);

public interface IAiCommentaryClient
{
    bool Configured { get; }
    string Model { get; }
    Task<AiTextResult> Complete(string system, string user, CancellationToken ct);
}

/// <summary>Used when no AI provider key is configured: the feature reports itself unavailable.</summary>
public sealed class UnconfiguredAiCommentaryClient : IAiCommentaryClient
{
    public bool Configured => false;
    public string Model => "";
    public Task<AiTextResult> Complete(string system, string user, CancellationToken ct) =>
        throw new RuleViolation("AI_UNAVAILABLE", "AI commentary is not available right now.", 503);
}

public sealed record AiConsentView(string Version, DateTimeOffset AcceptedAt, DateTimeOffset? WithdrawnAt);
public sealed record AiCommentaryStatus(bool Available, bool Enabled, string CurrentVersion, string Wording,
    AiConsentView? Consent, int DailyLimit, int UsedToday);
public sealed record AcceptAiConsent(string ConsentVersion);
public sealed record DebtCommentaryRequest(DateOnly? From = null, DateOnly? To = null);
public sealed record AiCommentaryReservation(int UsedToday, int DailyLimit);
public sealed record DebtCommentary(string? Text, bool Declined, string Model, DateOnly From, DateOnly To,
    DateOnly ComparisonFrom, DateOnly ComparisonTo, string SharedFigures, string Notice, DateTimeOffset GeneratedAt);

public sealed class DebtCommentaryService(IBudgetStore store, ICurrentUser user, TimeProvider clock,
    DebtPaymentService payments, IAiCommentaryClient ai)
{
    public const string ConsentVersion = "2026-12-06-ai-1";
    public const int DailyLimit = 10;
    public const string Wording =
        "AI commentary is optional. When you ask for it, Budgee sends a summary of this debt's report figures " +
        "(amounts paid, principal, interest, fees, corrections, due dates and their status, the debt type and interest rate, " +
        "and the notes about what is uncertain) to Anthropic, the provider of the Claude AI model, to write a short commentary. " +
        "Budgee does not send your name, email, the debt's name, reference numbers, receipts, notes you typed, or any account ids. " +
        "Commentary is generated each time you ask and is not saved by Budgee. Anthropic processes the summary under its commercial " +
        "terms and does not use it to train its models. The commentary is guidance, not financial advice, and can be wrong; " +
        "the report figures are the source of truth. You can turn this off at any time.";
    public const string Notice = "AI-written commentary based only on the figures above. It can be wrong and is not financial advice.";

    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Manila).DateTime);

    private async Task<AiConsent?> Row(CancellationToken ct) => (await store.List<AiConsent>(ct: ct)).SingleOrDefault();
    private static bool Active(AiConsent? row) => row is { WithdrawnAt: null } && row.ConsentVersion == ConsentVersion;

    public async Task<AiCommentaryStatus> Status(CancellationToken ct)
    {
        var row = await Row(ct);
        var used = row?.UsageOn == Today ? row.UsageCount : 0;
        return new(ai.Configured, ai.Configured && Active(row), ConsentVersion, Wording,
            row is null ? null : new(row.ConsentVersion, row.AcceptedAt, row.WithdrawnAt), DailyLimit, used);
    }

    public async Task<AiCommentaryStatus> Accept(AcceptAiConsent input, CancellationToken ct)
    {
        Rules.Require(input.ConsentVersion == ConsentVersion, "AI_CONSENT_CHANGED",
            "Review the current AI commentary terms before turning it on.", 409);
        var row = await Row(ct);
        if (row is null)
        {
            row = new AiConsent { UserId = user.Id };
            store.Add(row);
        }
        row.ConsentVersion = ConsentVersion;
        row.AcceptedAt = clock.GetUtcNow();
        row.WithdrawnAt = null;
        return await Status(ct);
    }

    public async Task<AiCommentaryStatus> Withdraw(CancellationToken ct)
    {
        var row = await Row(ct);
        if (row is { WithdrawnAt: null }) row.WithdrawnAt = clock.GetUtcNow();
        return await Status(ct);
    }

    /// <summary>Checks availability, consent and the daily limit, and counts one use. Runs inside the write transaction.</summary>
    public async Task<AiCommentaryReservation> Reserve(Guid debtId, CancellationToken ct)
    {
        Rules.Require(ai.Configured, "AI_UNAVAILABLE", "AI commentary is not available right now.", 503);
        var row = await Row(ct);
        Rules.Require(Active(row), "AI_CONSENT_REQUIRED", "Turn on AI commentary and accept its terms first.", 428);
        _ = await store.Find<Debt>(debtId, ct) ?? throw new RuleViolation("NOT_FOUND", "Debt not found.", 404);
        if (row!.UsageOn != Today) { row.UsageOn = Today; row.UsageCount = 0; }
        Rules.Require(row.UsageCount < DailyLimit, "AI_LIMIT_REACHED",
            $"You can ask for AI commentary {DailyLimit} times a day. Try again tomorrow.", 429);
        row.UsageCount++;
        return new(row.UsageCount, DailyLimit);
    }

    /// <summary>Builds the figures-only summary for the period and the period before it, and asks the AI for commentary.</summary>
    public async Task<DebtCommentary> Generate(Guid debtId, DebtCommentaryRequest input, CancellationToken ct)
    {
        Rules.Require(ai.Configured, "AI_UNAVAILABLE", "AI commentary is not available right now.", 503);
        Rules.Require(Active(await Row(ct)), "AI_CONSENT_REQUIRED", "Turn on AI commentary and accept its terms first.", 428);
        var debt = await store.Find<Debt>(debtId, ct) ?? throw new RuleViolation("NOT_FOUND", "Debt not found.", 404);
        var report = await payments.Report(debtId, input.From, input.To, ct);
        var length = report.To.DayNumber - report.From.DayNumber;
        var comparisonTo = report.From.AddDays(-1);
        var comparisonFrom = comparisonTo.AddDays(-length);
        var comparison = await payments.Report(debtId, comparisonFrom, comparisonTo, ct);
        var figures = SharedFigures(debt, report, comparison);
        var result = await ai.Complete(SystemPrompt, UserPrompt(figures), ct);
        var text = result.Refused || string.IsNullOrWhiteSpace(result.Text) ? null : result.Text.Trim();
        return new(text, text is null, result.Model, report.From, report.To, comparison.From, comparison.To,
            figures, Notice, clock.GetUtcNow());
    }

    private static string Php(long minor) => (minor / 100m).ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>The exact JSON sent to the provider. Public so tests and the app can show what was shared.</summary>
    public static string SharedFigures(Debt debt, DebtPaymentReport report, DebtPaymentReport comparison)
    {
        object Period(DebtPaymentReport r) => new
        {
            from = r.From.ToString("yyyy-MM-dd"),
            to = r.To.ToString("yyyy-MM-dd"),
            totalPaidPhp = Php(r.TotalPaidMinor),
            knownPrincipalPaidPhp = Php(r.KnownPrincipalMinor),
            interestPaidPhp = Php(r.InterestMinor),
            feesPaidPhp = Php(r.FeesMinor),
            paidWithUnknownSplitPhp = Php(r.UnknownAllocationMinor),
            correctedOrReversedPhp = Php(r.CorrectionsMinor),
            principalRestoredByCorrectionsPhp = Php(r.RestoredPrincipalMinor),
            netPaidPhp = Php(r.NetPaidMinor),
            netKnownPrincipalReductionPhp = Php(r.NetKnownPrincipalReductionMinor),
            balanceAdjustmentPhp = Php(r.BalanceAdjustmentMinor),
            scheduledDuePhp = Php(r.DueMinor),
            paidTowardScheduledDuePhp = Php(r.PaidTowardDueMinor),
            dues = r.Due.Select(d => new { on = d.DueOn.ToString("yyyy-MM-dd"), amountPhp = Php(d.AmountMinor), paidPhp = Php(d.PaidMinor), d.Status }),
            events = r.Events.Select(e => new
            {
                on = e.On.ToString("yyyy-MM-dd"), kind = e.Kind, amountPhp = Php(e.AmountMinor),
                principalPhp = e.PrincipalMinor is { } p ? Php(p) : null,
                interestPhp = e.InterestMinor is { } i ? Php(i) : null,
                feesPhp = e.FeesMinor is { } f ? Php(f) : null,
                splitUnknown = e.AllocationUnknown,
            }),
            uncertainties = r.Uncertainties,
        };
        var summary = new
        {
            currency = "PHP",
            debtType = debt.Type,
            annualInterestRatePercent = debt.AnnualRateBps is { } bps ? bps / 100m : (decimal?)null,
            regularPaymentPhp = Php(debt.MinimumMinor),
            termEndsOn = debt.EndsOn?.ToString("yyyy-MM-dd"),
            remainingVerifiedPrincipalPhp = Php(report.RemainingVerifiedPrincipalMinor),
            remainingAsOf = report.RemainingAsOf.ToString("yyyy-MM-dd"),
            reportPeriod = Period(report),
            previousPeriod = Period(comparison),
        };
        return JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true });
    }

    public const string SystemPrompt = """
        You write short commentary on one person's debt payment progress report for Budgee, a budgeting app in the Philippines.

        Use only the figures in the JSON you are given. It covers the report period and the period just before it, for comparison.
        Do not invent, estimate or extrapolate numbers that are not in it. Amounts are in Philippine pesos; write them like "PHP 1,250.00".

        Write for someone who may feel stressed about debt:
        - Start with what went well, if anything did (payments made, principal reduced, dues paid on time, improvement over the previous period).
        - Name setbacks plainly but kindly (missed or overdue dues, reversals, interest or fees taking a large share, less paid than before).
        - Explain each item listed under "uncertainties" in plain words, for example that a payment with an unknown principal and interest split is not yet counted as principal reduction.
        - End with one to three specific, practical next steps grounded in the figures, such as recording the split from a creditor statement or paying an overdue due first.

        Never promise or predict a payoff date, never guarantee an outcome, and never recommend specific financial products or lenders.
        This is not financial advice; do not claim to be a financial advisor.
        If the report period has no activity, say so briefly and suggest recording payments.

        Write plain text in 2 to 4 short paragraphs or a few short bullet lines, under 180 words in total. No headings, no tables, no markdown formatting other than "- " bullets.
        """;

    private static string UserPrompt(string figures) =>
        $"Here is the debt payment report summary as JSON. Write the commentary.\n\n<report>\n{figures}\n</report>";
}
