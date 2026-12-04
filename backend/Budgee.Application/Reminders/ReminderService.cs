using Budgee.Application.Planning;
using Budgee.Application.Shared;
using Budgee.Domain.Obligations;
using Budgee.Domain.Reminders;
using Budgee.Domain.Reports;
using Budgee.Domain.Shared;

namespace Budgee.Application.Reminders;

public sealed record ReminderPreferences(bool PaymentDueEnabled, bool ShortageEnabled, bool WeeklyReportEnabled, int LeadDays);
public sealed record NoticeView(Guid Id, NoticeKind Kind, Guid SubjectId, DateOnly On, string Title, string Message,
    DateTimeOffset CreatedAt, bool Read);
public sealed record ReminderRun(int Created);

public sealed class ReminderService(IBudgetStore store, BudgetService budget, ICurrentUser user, TimeProvider clock)
{
    private static readonly ReminderPreferences Defaults = new(true, true, true, 2);

    public async Task<ReminderPreferences> Preferences(CancellationToken ct) =>
        (await store.List<ReminderSettings>(ct: ct)).SingleOrDefault() is { } s
            ? new(s.PaymentDueEnabled, s.ShortageEnabled, s.WeeklyReportEnabled, s.LeadDays) : Defaults;

    public async Task<ReminderPreferences> Update(ReminderPreferences input, CancellationToken ct)
    {
        Rules.Require(input.LeadDays is >= 0 and <= 7, "INVALID_LEAD_DAYS", "Choose 0 to 7 days before the due date.");
        var settings = (await store.List<ReminderSettings>(ct: ct)).SingleOrDefault();
        if (settings is null) store.Add(settings = new ReminderSettings { UserId = user.Id });
        settings.PaymentDueEnabled = input.PaymentDueEnabled;
        settings.ShortageEnabled = input.ShortageEnabled;
        settings.WeeklyReportEnabled = input.WeeklyReportEnabled;
        settings.LeadDays = input.LeadDays;
        settings.UpdatedAt = clock.GetUtcNow();
        return input;
    }

    // Daily job. Creates at most one notice per (kind, subject, date); reruns add nothing.
    public async Task<ReminderRun> CreateDue(CancellationToken ct)
    {
        var prefs = await Preferences(ct);
        var today = budget.Today;
        var through = today.AddDays(prefs.LeadDays);
        var existing = (await store.List<InAppNotice>(n => n.On >= today.AddDays(-1), ct)).Select(n => n.DedupKey).ToHashSet();
        var created = 0;
        void Add(NoticeKind kind, Guid subject, DateOnly on)
        {
            var key = $"{kind}:{subject}:{on:yyyy-MM-dd}";
            if (!existing.Add(key)) return;
            store.Add(new InAppNotice { UserId = user.Id, Kind = kind, DedupKey = key, SubjectId = subject, On = on, CreatedAt = clock.GetUtcNow() });
            created++;
        }
        if (prefs.PaymentDueEnabled)
            foreach (var o in await store.List<Obligation>(o => !o.IsCancelled && o.PaidMinor < o.AmountMinor && o.DueOn >= today && o.DueOn <= through, ct))
                Add(NoticeKind.PaymentDue, o.Id, o.DueOn);
        if (prefs.ShortageEnabled)
            foreach (var s in (await budget.Forecast(through, ct)).Shortages.Where(s => s.On <= through))
                Add(NoticeKind.Shortage, s.ObligationId, s.On);
        return new(created);
    }

    // One notice per report, dated the day it was announced.
    public async Task NotifyReportReady(Guid reportId, CancellationToken ct)
    {
        if (!(await Preferences(ct)).WeeklyReportEnabled) return;
        var key = $"{NoticeKind.WeeklyReportReady}:{reportId}";
        if ((await store.List<InAppNotice>(n => n.DedupKey == key, ct)).Count > 0) return;
        store.Add(new InAppNotice { UserId = user.Id, Kind = NoticeKind.WeeklyReportReady, DedupKey = key, SubjectId = reportId, On = budget.Today, CreatedAt = clock.GetUtcNow() });
    }

    // Suppression is rechecked on every read, so a reminder for something paid, cancelled
    // or no longer short, or for a category turned off, is never shown.
    public async Task<IReadOnlyList<NoticeView>> Active(CancellationToken ct)
    {
        var prefs = await Preferences(ct);
        var today = budget.Today;
        var notices = await store.List<InAppNotice>(n => n.DismissedAt == null && n.On >= today.AddDays(-7), ct);
        var obligationIds = notices.Where(n => n.Kind != NoticeKind.WeeklyReportReady).Select(n => n.SubjectId).Distinct().ToList();
        var open = obligationIds.Count == 0 ? new HashSet<Guid>()
            : (await store.List<Obligation>(o => obligationIds.Contains(o.Id) && !o.IsCancelled && o.PaidMinor < o.AmountMinor, ct)).Select(o => o.Id).ToHashSet();
        var shortages = notices.Any(n => n.Kind == NoticeKind.Shortage) && prefs.ShortageEnabled
            ? (await budget.Forecast(today.AddDays(prefs.LeadDays), ct)).Shortages.Select(s => s.ObligationId).ToHashSet() : [];
        return notices.Where(n => n.Kind switch
            {
                NoticeKind.PaymentDue => prefs.PaymentDueEnabled && open.Contains(n.SubjectId) && n.On >= today,
                NoticeKind.Shortage => prefs.ShortageEnabled && open.Contains(n.SubjectId) && shortages.Contains(n.SubjectId),
                NoticeKind.WeeklyReportReady => prefs.WeeklyReportEnabled,
                _ => false
            })
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => View(n, today)).ToList();
    }

    public async Task<MutationResult> Mark(Guid id, bool dismiss, CancellationToken ct)
    {
        var notice = await store.Find<InAppNotice>(id, ct) ?? throw new RuleViolation("NOT_FOUND", "Notice not found.", 404);
        var now = clock.GetUtcNow();
        notice.ReadAt ??= now;
        if (dismiss) notice.DismissedAt ??= now;
        return new(id);
    }

    // Generic wording only: no amount, payee, debt name or balance.
    private static NoticeView View(InAppNotice n, DateOnly today)
    {
        var days = n.On.DayNumber - today.DayNumber;
        var when = days switch { 0 => "today", 1 => "tomorrow", > 1 => $"in {days} days", _ => "recently" };
        var (title, message) = n.Kind switch
        {
            NoticeKind.PaymentDue => ("Payment due " + when, "Open Budgee to review the payment."),
            NoticeKind.Shortage => ("Possible shortage " + when, "Your plan may not cover a payment. Review it in Budgee."),
            _ => ("Your weekly report is ready", "See how last week went.")
        };
        return new(n.Id, n.Kind, n.SubjectId, n.On, title, message, n.CreatedAt, n.ReadAt is not null);
    }
}
