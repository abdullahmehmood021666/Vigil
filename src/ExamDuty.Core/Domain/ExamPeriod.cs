namespace ExamDuty.Core.Domain;

/// <summary>A named examination period containing sessions and a roster.</summary>
public sealed class ExamPeriod
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsActive { get; set; }
    public bool ReserveInstructors { get; set; }
    public ICollection<ExamSession> Sessions { get; } = new List<ExamSession>();
    public Roster? Roster { get; set; }
}
