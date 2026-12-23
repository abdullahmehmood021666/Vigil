using ExamDuty.Core.Rules;

namespace ExamDuty.Core.Domain;

/// <summary>An exam scheduled within an examination period.</summary>
public sealed class ExamSession
{
    public int Id { get; set; }
    public int ExamPeriodId { get; set; }
    public string CourseCode { get; set; } = string.Empty;
    public string CourseTitle { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public ExamPeriod ExamPeriod { get; set; } = null!;
    public int? Students { get; set; }
    public string? RequiredRoomType { get; set; }
    public ICollection<ExaminationOffering> Offerings { get; } = new List<ExaminationOffering>();
    public ICollection<RoomSession> RoomSessions { get; } = new List<RoomSession>();

    /// <summary>Gets this session's duration in hours.</summary>
    public decimal Hours => (decimal)(EndTime - StartTime).TotalHours;

    /// <summary>Checks whether two sessions share any time on the same date.</summary>
    /// <param name="other">The session to compare.</param>
    /// <returns>True when the sessions overlap.</returns>
    public bool OverlapsWith(ExamSession other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var thisWindow = new TimeWindow(Date, StartTime, EndTime);
        var otherWindow = new TimeWindow(other.Date, other.StartTime, other.EndTime);
        return thisWindow.OverlapsWith(otherWindow);
    }
}
