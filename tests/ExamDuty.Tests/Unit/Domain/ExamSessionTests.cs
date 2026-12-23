using ExamDuty.Core.Domain;
using Xunit;

namespace ExamDuty.Tests.Unit.Domain;

public sealed class ExamSessionTests
{
    [Fact]
    [Trait("Req", "BR-01")]
    public void OverlapsWith_AdjacentSessions_ReturnsFalse()
    {
        var first = Session("09:00", "10:00");
        var second = Session("10:00", "11:00");

        Assert.False(first.OverlapsWith(second));
    }

    [Theory]
    [InlineData("09:00", "11:00", "10:00", "12:00")]
    [InlineData("09:00", "12:00", "10:00", "11:00")]
    [Trait("Req", "BR-01")]
    public void OverlapsWith_IntersectingSessions_ReturnsTrue(
        string firstStart,
        string firstEnd,
        string secondStart,
        string secondEnd)
    {
        var first = Session(firstStart, firstEnd);
        var second = Session(secondStart, secondEnd);

        Assert.True(first.OverlapsWith(second));
    }

    [Fact]
    [Trait("Req", "BR-01")]
    public void OverlapsWith_DifferentDates_ReturnsFalse()
    {
        var first = Session("09:00", "11:00");
        var second = Session("09:00", "11:00", _date.AddDays(1));

        Assert.False(first.OverlapsWith(second));
    }

    [Fact]
    [Trait("Req", "FR-04")]
    public void Hours_ReturnsDurationInHours()
    {
        var session = Session("09:30", "12:00");

        Assert.Equal(2.5m, session.Hours);
    }

    private static readonly DateOnly _date = new(2026, 1, 12);

    private static ExamSession Session(string start, string end, DateOnly? date = null) => new()
    {
        Date = date ?? _date,
        StartTime = TimeOnly.Parse(start),
        EndTime = TimeOnly.Parse(end)
    };
}
