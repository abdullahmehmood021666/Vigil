using ExamDuty.Core.Rules;
using Xunit;

namespace ExamDuty.Tests.Unit.Rules;

public sealed class TimeWindowTests
{
    [Fact]
    [Trait("Req", "BR-01")]
    public void OverlapsWith_AdjacentWindows_ReturnsFalse()
    {
        var first = Window("09:00", "10:00");
        var second = Window("10:00", "11:00");

        Assert.False(first.OverlapsWith(second));
        Assert.False(second.OverlapsWith(first));
    }

    [Theory]
    [InlineData("09:00", "11:00", "10:00", "12:00")]
    [InlineData("09:00", "12:00", "10:00", "11:00")]
    [InlineData("10:00", "11:00", "09:00", "12:00")]
    [Trait("Req", "BR-01")]
    public void OverlapsWith_PartialOrNestedWindows_ReturnsTrue(
        string firstStart,
        string firstEnd,
        string secondStart,
        string secondEnd)
    {
        var first = Window(firstStart, firstEnd);
        var second = Window(secondStart, secondEnd);

        Assert.True(first.OverlapsWith(second));
        Assert.True(second.OverlapsWith(first));
    }

    [Fact]
    [Trait("Req", "BR-01")]
    public void OverlapsWith_DifferentDates_ReturnsFalse()
    {
        var first = Window("09:00", "11:00");
        var second = first with { Date = first.Date.AddDays(1) };

        Assert.False(first.OverlapsWith(second));
    }

    private static TimeWindow Window(string start, string end) =>
        new(new DateOnly(2026, 1, 12), TimeOnly.Parse(start), TimeOnly.Parse(end));
}
