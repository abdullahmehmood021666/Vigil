namespace ExamDuty.Core.Rules;

/// <summary>A time interval on a single calendar date.</summary>
/// <param name="Date">The date on which the interval occurs.</param>
/// <param name="Start">The inclusive start time.</param>
/// <param name="End">The exclusive end time.</param>
public sealed record TimeWindow(DateOnly Date, TimeOnly Start, TimeOnly End)
{
    /// <summary>Checks whether this interval shares any time with another interval.</summary>
    /// <param name="other">The interval to compare.</param>
    /// <returns>True when both intervals occur on the same date and overlap.</returns>
    public bool OverlapsWith(TimeWindow other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Date == other.Date && Start < other.End && other.Start < End;
    }
}
