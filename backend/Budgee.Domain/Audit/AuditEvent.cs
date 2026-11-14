using Budgee.Domain.Shared;
namespace Budgee.Domain.Audit;

public sealed class AuditEvent : OwnedRecord
{
    public string Action { get; set; } = "";
    public Guid EntityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? Reason { get; set; }
    public string? DataJson { get; set; }
}
public sealed class MutationReceipt : OwnedRecord
{
    public Guid Key { get; set; }
    public string Fingerprint { get; set; } = "";
    public string ResultJson { get; set; } = "";
}
