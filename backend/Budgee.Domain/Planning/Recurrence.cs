using Budgee.Domain.Shared;
namespace Budgee.Domain.Planning;

public enum Frequency { Once, Weekly, Biweekly, Semimonthly, Monthly }
public static class Recurrence
{
    // Local calendar dates; monthly dates retain their original anchor after February.
    // Semimonthly means 15th and final day. Irregular entries use Once.
    public static IReadOnlyList<DateOnly> Expand(DateOnly first, Frequency frequency, DateOnly end)
    {
        Rules.Require(Enum.IsDefined(frequency), "INVALID_FREQUENCY", "Choose a supported frequency.");
        Rules.Require(end >= first && end <= first.AddYears(100), "INVALID_RANGE", "The recurrence range is not supported.");
        if (frequency == Frequency.Semimonthly)
            Rules.Require(first.Day == 15 || first.Day == DateTime.DaysInMonth(first.Year, first.Month), "INVALID_ANCHOR", "Semimonthly schedules start on the 15th or month end.");
        var result = new List<DateOnly>();
        for (var i = 0; ; i++)
        {
            var date = frequency switch
            {
                Frequency.Once => first,
                Frequency.Weekly => first.AddDays(i * 7),
                Frequency.Biweekly => first.AddDays(i * 14),
                Frequency.Monthly => first.AddMonths(i),
                Frequency.Semimonthly => SemiMonthly(first, i),
                _ => throw new InvalidOperationException()
            };
            if (date > end) break;
            result.Add(date);
            if (frequency == Frequency.Once) break;
            Rules.Require(result.Count <= 5000, "RECORD_LIMIT", "This recurrence exceeds the supported materialization limit.", 409);
        }
        return result;
    }
    public static Frequency Infer(DateOnly anchor, IReadOnlyList<DateOnly> materialized)
    {
        if (materialized.Count <= 1) return Frequency.Once;
        var dates = materialized.Distinct().Order().ToArray();
        var end = dates[^1];
        foreach (var candidate in new[] { Frequency.Weekly, Frequency.Biweekly, Frequency.Semimonthly, Frequency.Monthly })
        {
            try
            {
                if (Expand(anchor, candidate, end).SequenceEqual(dates)) return candidate;
            }
            catch (RuleViolation) { }
        }
        return Frequency.Once;
    }
    private static DateOnly SemiMonthly(DateOnly first, int index)
    {
        var offset = index + (first.Day == 15 ? 0 : 1);
        var month = new DateOnly(first.Year, first.Month, 1).AddMonths(offset / 2);
        return new DateOnly(month.Year, month.Month, offset % 2 == 0 ? 15 : DateTime.DaysInMonth(month.Year, month.Month));
    }
}
