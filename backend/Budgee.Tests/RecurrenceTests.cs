using Budgee.Domain.Planning;
using Budgee.Domain.Shared;
namespace Budgee.Tests;

public sealed class RecurrenceTests
{
    [Fact]
    public void MonthlyAnchorSurvivesFebruary()
    {
        Assert.Equal(new[] { new DateOnly(2027, 1, 31), new(2027, 2, 28), new(2027, 3, 31) },
            Recurrence.Expand(new(2027, 1, 31), Frequency.Monthly, new(2027, 3, 31)));
    }
    [Fact]
    public void SemiMonthlyUsesFifteenthAndLastDay()
    {
        Assert.Equal(new[] { new DateOnly(2028, 2, 15), new(2028, 2, 29), new(2028, 3, 15), new(2028, 3, 31) },
            Recurrence.Expand(new(2028, 2, 15), Frequency.Semimonthly, new(2028, 3, 31)));
    }
    [Theory]
    [InlineData(Frequency.Weekly, 5)]
    [InlineData(Frequency.Biweekly, 3)]
    [InlineData(Frequency.Once, 1)]
    public void FrequenciesAreBounded(Frequency frequency, int expected) =>
        Assert.Equal(expected, Recurrence.Expand(new(2026, 10, 10), frequency, new(2026, 11, 7)).Count);
    [Fact] public void UndefinedFrequencyRejected() => Assert.Throws<RuleViolation>(() => Recurrence.Expand(new(2026, 10, 10), (Frequency)99, new(2026, 11, 7)));
}
