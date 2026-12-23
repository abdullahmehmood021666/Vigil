namespace ExamDuty.Core.Domain;

/// <summary>A date and time interval during which a staff member cannot work.</summary>
public sealed class UnavailablePeriod
{
    public int Id { get; set; }
    public int StaffId { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public string? Reason { get; set; }
    public Staff Staff { get; set; } = null!;
}
