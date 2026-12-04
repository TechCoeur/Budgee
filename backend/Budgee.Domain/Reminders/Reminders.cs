using Budgee.Domain.Shared;
namespace Budgee.Domain.Reminders;

// BG-34, in-app only. Push (FCM) waits for the native apps; these records are the
// channel-independent part a later push sender can reuse.
public enum NoticeKind { PaymentDue, Shortage, WeeklyReportReady }

public sealed class ReminderSettings : OwnedRecord
{
    public bool PaymentDueEnabled { get; set; } = true;
    public bool ShortageEnabled { get; set; } = true;
    public bool WeeklyReportEnabled { get; set; } = true;
    // Days before a due date to start reminding (0 = on the day only).
    public int LeadDays { get; set; } = 2;
    public DateTimeOffset UpdatedAt { get; set; }
}

// Holds only ids and dates: no amount, payee, debt name or balance. The app shows
// generic wording and loads details from the authenticated API.
public sealed class InAppNotice : OwnedRecord
{
    public NoticeKind Kind { get; set; }
    public string DedupKey { get; set; } = "";
    public Guid SubjectId { get; set; }
    public DateOnly On { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public DateTimeOffset? DismissedAt { get; set; }
}
