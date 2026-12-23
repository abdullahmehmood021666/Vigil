namespace ExamDuty.Core.Domain;

/// <summary>A copied duty value preserved as part of an immutable published roster.</summary>
public sealed class PublishedDuty
{
    public int Id { get; init; }
    public int RosterVersionId { get; init; }
    public int StaffId { get; init; }
    public string StaffName { get; init; } = string.Empty;
    public string EmployeeNumber { get; init; } = string.Empty;
    public string CourseCode { get; init; } = string.Empty;
    public string CourseTitle { get; init; } = string.Empty;
    public string RoomName { get; init; } = string.Empty;
    public DateOnly Date { get; init; }
    public TimeOnly StartTime { get; init; }
    public TimeOnly EndTime { get; init; }
    public decimal Hours { get; init; }
    public RosterVersion RosterVersion { get; init; } = null!;
}
