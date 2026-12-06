using System.Security.Cryptography;
using System.Text;
using Budgee.Domain.Obligations;
using Budgee.Domain.Shared;
namespace Budgee.Domain.Planning;

public enum PlannedPaymentStatus { Active, Completed, Cancelled }
public enum SetAsideMode { Even, Fixed }

// BG-65: a planned early or bulk payment toward a debt, loan or card, or toward a bill occurrence.
// Money is set aside virtually from today and from each payday before the target date. Set-asides
// are protected like obligations (they reduce safe-to-spend) but never move cash; the real payment
// is recorded when the user pays, which releases the set-aside.
public sealed class PlannedPayment : OwnedRecord
{
    public string Name { get; set; } = "";
    public Guid? DebtId { get; set; }
    public Guid? ObligationId { get; set; }
    public long TargetMinor { get; set; }
    public DateOnly TargetOn { get; set; }
    public DateOnly StartOn { get; set; }
    public SetAsideMode Mode { get; set; }
    public long? FixedMinor { get; set; }
    public PlannedPaymentStatus Status { get; set; }
    public Guid? PaymentId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

public sealed record SetAsideSlot(DateOnly On, long AmountMinor, bool Accumulated);
public sealed record SetAsideSchedule(IReadOnlyList<SetAsideSlot> Slots, long AccumulatedMinor, long RemainingMinor, bool FixedFallsShort);

public static class PlannedPayments
{
    public const string Category = "Set-aside";

    /// <summary>
    /// One slot today (the plan's start) and one on each payday after the start and before the target date.
    /// Even mode splits the target across the slots (earlier slots take any leftover centavos). Fixed mode
    /// sets aside the fixed amount per slot; if that cannot reach the target in time the last slot takes the
    /// rest, so the full target is always protected, and the schedule says so.
    /// </summary>
    public static SetAsideSchedule Schedule(PlannedPayment plan, IEnumerable<DateOnly> paydays, DateOnly today)
    {
        var dates = new List<DateOnly> { plan.StartOn };
        dates.AddRange(paydays.Distinct().Where(d => d > plan.StartOn && d < plan.TargetOn).Order());
        var amounts = new long[dates.Count];
        var fallsShort = false;
        if (plan.Mode == SetAsideMode.Fixed && plan.FixedMinor is { } fixedMinor)
        {
            var left = plan.TargetMinor;
            for (var i = 0; i < dates.Count && left > 0; i++) { amounts[i] = Math.Min(fixedMinor, left); left -= amounts[i]; }
            if (left > 0) { amounts[^1] += left; fallsShort = true; }
        }
        else
        {
            var each = plan.TargetMinor / dates.Count;
            var extra = plan.TargetMinor % dates.Count;
            for (var i = 0; i < dates.Count; i++) amounts[i] = each + (i < extra ? 1 : 0);
        }
        var slots = dates.Select((d, i) => new SetAsideSlot(d, amounts[i], d <= today)).Where(s => s.AmountMinor > 0).ToList();
        var accumulated = slots.Where(s => s.Accumulated).Sum(s => s.AmountMinor);
        return new(slots, accumulated, plan.TargetMinor - accumulated, fallsShort);
    }

    /// <summary>Read-only obligations that protect each set-aside slot in the forecast and payday views.</summary>
    public static IEnumerable<Obligation> AsObligations(PlannedPayment plan, SetAsideSchedule schedule) =>
        schedule.Slots.Select(s => new Obligation
        {
            Id = SlotId(plan.Id, s.On), UserId = plan.UserId, SeriesId = plan.Id, Name = plan.Name,
            Kind = ObligationKind.SetAside, AmountMinor = s.AmountMinor, DueOn = s.On, Category = Category, DebtId = null
        });

    public static Guid SlotId(Guid planId, DateOnly on) =>
        new(MD5.HashData(Encoding.UTF8.GetBytes($"budgee:set-aside:{planId}:{on:yyyy-MM-dd}")));

    /// <summary>
    /// Interest saved by paying <paramref name="lumpMinor"/> early, comparing simple monthly interest with
    /// the regular monthly minimum with and without the lump sum after <paramref name="monthsUntil"/> months.
    /// Null when the rate or a regular minimum is unknown, or the minimum never clears the balance.
    /// </summary>
    public static long? InterestSaved(long balanceMinor, int? annualRateBps, long? monthlyMinimumMinor, long lumpMinor, int monthsUntil)
    {
        if (annualRateBps is not { } rate || monthlyMinimumMinor is not { } minimum || minimum <= 0 || balanceMinor <= 0) return null;
        long? Total(long lump)
        {
            var balance = balanceMinor; long interest = 0;
            for (var month = 1; month <= DebtStrategy.MaximumMonths && balance > 0; month++)
            {
                if (month == Math.Max(1, monthsUntil) && lump > 0) balance = Math.Max(0, balance - lump);
                if (balance == 0) break;
                var charge = (long)Math.Round((decimal)balance * rate / 120_000, MidpointRounding.AwayFromZero);
                interest += charge;
                balance = Math.Max(0, balance + charge - minimum);
            }
            return balance > 0 ? null : interest;
        }
        var without = Total(0);
        var with = Total(lumpMinor);
        return without is { } a && with is { } b ? Math.Max(0, a - b) : null;
    }
}
