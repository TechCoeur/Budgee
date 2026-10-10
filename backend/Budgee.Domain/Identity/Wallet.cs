using Budgee.Domain.Shared;
namespace Budgee.Domain.Identity;

// Confirmed cash snapshot. Expected income and virtual reservations never change it.
public sealed class Wallet : OwnedRecord
{
    public string Currency { get; set; } = "PHP";
    public string Timezone { get; set; } = "Asia/Manila";
    public long AvailableMinor { get; set; }
    public long BufferMinor { get; set; }
    public long PlannedSavingsMinor { get; set; }
}
