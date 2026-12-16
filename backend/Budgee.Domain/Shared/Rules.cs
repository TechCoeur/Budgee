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
