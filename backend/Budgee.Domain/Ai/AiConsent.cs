using Budgee.Domain.Shared;
namespace Budgee.Domain.Ai;

// BG-57: explicit, versioned opt-in to optional AI commentary. One row per user. Withdrawing keeps the
// row (with WithdrawnAt set) so the app can show when consent was last given or withdrawn; no AI call
// is made unless ConsentVersion matches the current wording and WithdrawnAt is null.
public sealed class AiConsent : OwnedRecord
{
    public string ConsentVersion { get; set; } = "";
    public DateTimeOffset AcceptedAt { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
    // Daily usage counter for the on-demand commentary rate limit (Asia/Manila day).
    public DateOnly? UsageOn { get; set; }
    public int UsageCount { get; set; }
}
