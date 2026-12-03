using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Budgee.Application.Shared;
using Budgee.Domain.Audit;
using Budgee.Domain.Planning;
using Budgee.Domain.Shared;

namespace Budgee.Application.Planning;

public sealed record PlanVersion(Guid Id, string Status, string InputHash, DateTimeOffset CreatedAt,
    ForecastResult Snapshot, Guid? BasedOn = null, string? Reason = null)
{
    public int CalculationVersion { get; init; } = 1;
}
public sealed record AcceptPlan(Guid ProposalId, string InputHash);
public sealed record OverridePlan(Guid AcceptedId, string InputHash, Guid ObligationId, long ConfirmedMinor, string Reason);
public sealed record OverridePreview(FundingAllocation Before, FundingAllocation After,
    IReadOnlyList<FundingAllocation> Affected, string InputHash, bool CreatesShortfall);

// Plan snapshots live in the append-only audit ledger. The latest acceptance is active;
// earlier acceptances remain readable as superseded versions.
public sealed class PlanService(IBudgetStore store, BudgetService budget, ICurrentUser user, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string Hash(ForecastResult forecast)
    {
        var canonical = forecast with { CalculatedAt = null };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canonical, Json))));
    }
    private static PlanVersion Read(AuditEvent record) => JsonSerializer.Deserialize<PlanVersion>(record.DataJson!, Json)!;
    private async Task<List<AuditEvent>> Records(CancellationToken ct) =>
        (await store.List<AuditEvent>(e => e.Action == "PlanProposed" || e.Action == "PlanAccepted", ct))
        .OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToList();
    private void Append(string action, PlanVersion version) => store.Add(new AuditEvent
    {
        UserId = user.Id, Action = action, EntityId = version.Id, CreatedAt = version.CreatedAt,
        Reason = version.Reason, DataJson = JsonSerializer.Serialize(version, Json)
    });
    public async Task<PlanVersion> Propose(DateOnly end, CancellationToken ct)
    {
        var forecast = await budget.Forecast(end, ct);
        var version = new PlanVersion(Guid.NewGuid(), "proposed", Hash(forecast), clock.GetUtcNow(), forecast);
        Append("PlanProposed", version);
        return version;
    }
    public async Task<PlanVersion?> Current(CancellationToken ct)
    {
        var accepted = (await Records(ct)).Where(x => x.Action == "PlanAccepted").LastOrDefault();
        if (accepted is null) return null;
        var version = Read(accepted);
        if (version.Snapshot.HorizonEnd < budget.Today) return version with { Status = "stale" };
        var current = await budget.Forecast(version.Snapshot.HorizonEnd, ct);
        return Hash(current) == version.InputHash ? version : version with { Status = "stale" };
    }
    public async Task<IReadOnlyList<PlanVersion>> History(CancellationToken ct)
    {
        var records = await Records(ct);
        var latest = records.LastOrDefault(x => x.Action == "PlanAccepted")?.EntityId;
        return records.Select(e =>
        {
            var v = Read(e);
            return e.Action == "PlanAccepted" && v.Id != latest ? v with { Status = "superseded" } : v;
        }).ToList();
    }
    public async Task<PlanVersion> Accept(AcceptPlan input, CancellationToken ct)
    {
        var records = await Records(ct);
        var proposal = records.LastOrDefault(e => e.Action == "PlanProposed" && e.EntityId == input.ProposalId);
        Rules.Require(proposal is not null, "PLAN_NOT_FOUND", "Proposed plan not found.", 404);
        Rules.Require(records.FindLastIndex(e => e.Action == "PlanAccepted") < records.IndexOf(proposal!),
            "STALE_PLAN", "A newer plan was accepted. Create a new proposal.", 409);
        var saved = Read(proposal!);
        Rules.Require(saved.InputHash == input.InputHash, "STALE_PLAN", "Plan version does not match the preview.", 409);
        Rules.Require(saved.Snapshot.HorizonEnd >= budget.Today, "STALE_PLAN", "The proposal has expired. Refresh the plan.", 409);
        var current = await budget.Forecast(saved.Snapshot.HorizonEnd, ct);
        Rules.Require(Hash(current) == saved.InputHash, "STALE_PLAN", "Money or commitments changed. Refresh the plan.", 409);
        var accepted = new PlanVersion(Guid.NewGuid(), "accepted", saved.InputHash, clock.GetUtcNow(), saved.Snapshot, saved.Id);
        Append("PlanAccepted", accepted);
        return accepted;
    }
    public async Task<OverridePreview> Preview(OverridePlan input, CancellationToken ct)
    {
        var active = await Current(ct);
        Rules.Require(active is not null && active.Status == "accepted" && active.Id == input.AcceptedId && active.InputHash == input.InputHash,
            "STALE_PLAN", "Refresh the accepted plan before changing funding.", 409);
        var fresh = await budget.Forecast(active!.Snapshot.HorizonEnd, ct);
        Rules.Require(Hash(fresh) == active.InputHash, "STALE_PLAN", "Money or commitments changed. Refresh the plan.", 409);
        Rules.Money(input.ConfirmedMinor);
        var reason = input.Reason?.Trim() ?? "";
        Rules.Require(reason.Length is >= 3 and <= 300, "INVALID_REASON", "Enter a reason of 3 to 300 characters.");
        var funding = active.Snapshot.Funding?.ToList() ?? [];
        var index = funding.FindIndex(x => x.ObligationId == input.ObligationId);
        Rules.Require(index >= 0, "PLAN_ITEM_NOT_FOUND", "Choose an obligation in this plan.", 404);
        var before = funding[index];
        var ceiling = before.ConfirmedMinor + before.ShortfallMinor;
        Rules.Require(input.ConfirmedMinor <= ceiling, "EXCESS_ALLOCATION", "Funding exceeds the unpaid amount.", 409);
        Rules.Require(input.ConfirmedMinor != before.ConfirmedMinor, "NO_CHANGE", "Choose a different confirmed allocation.");
        var delta = input.ConfirmedMinor - before.ConfirmedMinor;
        var others = funding.Where(x => x.ObligationId != input.ObligationId).ToList();
        if (delta > 0)
        {
            // Use unassigned cash, then optional allocations, then protected ones.
            // A user-requested risky override is previewed with explicit affected
            // essentials/minimums and remaining shortages before confirmation.
            var donors = others.OrderBy(x => active.Snapshot.Timeline.Any(t => t.Id == x.ObligationId &&
                (t.Kind == "OtherExpense" || t.Kind == "DebtAdditional")) ? 0 : 1)
                .ThenByDescending(x => x.DueOn).ThenByDescending(x => x.ObligationId).ToList();
            var free = Math.Max(0, active.Snapshot.ConfirmedAvailableMinor - active.Snapshot.Breakdown.ReservedMinor
                - active.Snapshot.Breakdown.BufferMinor - active.Snapshot.Breakdown.PlannedSavingsMinor
                - funding.Sum(x => x.ConfirmedMinor));
            Rules.Require(delta <= free + donors.Sum(x => x.ConfirmedMinor), "INSUFFICIENT_CASH",
                "The requested funding exceeds available confirmed allocations.", 409);
            var remaining = delta - Math.Min(delta, free);
            foreach (var donor in donors.Where(x => remaining > 0))
            {
                var taken = Math.Min(remaining, donor.ConfirmedMinor);
                var pos = others.FindIndex(x => x.ObligationId == donor.ObligationId);
                others[pos] = donor with { ConfirmedMinor = donor.ConfirmedMinor - taken, ShortfallMinor = donor.ShortfallMinor + taken };
                remaining -= taken;
            }
        }
        var after = before with { ConfirmedMinor = input.ConfirmedMinor, ShortfallMinor = before.ShortfallMinor - delta };
        Rules.Require(after.ShortfallMinor >= 0, "EXCESS_ALLOCATION", "Funding exceeds the unpaid amount.", 409);
        return new(before, after, others.Where(x => funding.Any(old => old.ObligationId == x.ObligationId && old != x)).ToList(),
            active.InputHash, after.ShortfallMinor > 0 || others.Any(x => x.ShortfallMinor > 0));
    }
    public async Task<PlanVersion> ConfirmOverride(OverridePlan input, CancellationToken ct)
    {
        var preview = await Preview(input, ct);
        var active = (await Current(ct))!;
        var funding = active.Snapshot.Funding!.Select(x => x.ObligationId == input.ObligationId ? preview.After :
            preview.Affected.FirstOrDefault(a => a.ObligationId == x.ObligationId) ?? x).ToList();
        var snapshot = active.Snapshot with { Funding = funding, CalculatedAt = clock.GetUtcNow() };
        var version = new PlanVersion(Guid.NewGuid(), "accepted", active.InputHash, clock.GetUtcNow(), snapshot,
            active.Id, input.Reason.Trim());
        Append("PlanAccepted", version);
        return version;
    }
}
