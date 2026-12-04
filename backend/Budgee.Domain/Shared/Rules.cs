namespace Budgee.Domain.Shared;

public sealed class RuleViolation(string code, string message, int status = 400) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

public static class Rules
{
    public const long MaximumAmount = 1_000_000_000_000;
    public static long Money(long amount, bool positive = false)
    {
        Require(amount >= (positive ? 1 : 0) && amount <= MaximumAmount, "INVALID_AMOUNT", "Enter a valid amount in centavos.");
        return amount;
    }
    public static long Ledger(long amount)
    {
        Require(amount >= -MaximumAmount && amount <= MaximumAmount, "INVALID_AMOUNT", "Confirmed cash is outside the supported range.");
        return amount;
    }
    public static string Name(string name)
    {
        Require(!string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 100, "INVALID_NAME", "Enter a name of 1 to 100 characters.");
        return name.Trim();
    }
    public const int MaximumImageBytes = 2_000_000;
    /// <summary>Accepts only a non-empty JPEG or PNG under 2 MB whose bytes match its declared type.</summary>
    public static bool IsImage(string fileName, string contentType, byte[]? data) =>
        data is { Length: >= 1 and <= MaximumImageBytes } &&
        fileName.Trim().Length is >= 1 and <= 100 &&
        (contentType == "image/jpeg" && data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF ||
         contentType == "image/png" && data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
    public static void Require(bool condition, string code, string message, int status = 400)
    {
        if (!condition) throw new RuleViolation(code, message, status);
    }
}

public abstract class OwnedRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
}
