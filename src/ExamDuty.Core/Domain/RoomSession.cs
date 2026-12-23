namespace ExamDuty.Core.Domain;

/// <summary>The staffing requirement for one room during an exam session.</summary>
public sealed class RoomSession
{
    public int Id { get; set; }
    public int ExamSessionId { get; set; }
    public int RoomId { get; set; }
    public int RequiredInvigilators { get; set; }
    public ExamSession ExamSession { get; set; } = null!;
    public Room Room { get; set; } = null!;
    public ICollection<DutyAssignment> DutyAssignments { get; } = new List<DutyAssignment>();
}
