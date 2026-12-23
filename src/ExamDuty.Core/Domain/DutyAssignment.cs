namespace ExamDuty.Core.Domain;

/// <summary>A mutable staff assignment in the current roster draft.</summary>
public sealed class DutyAssignment
{
    public int Id { get; set; }
    public int RosterId { get; set; }
    public int RoomSessionId { get; set; }
    public int StaffId { get; set; }
    public AssignmentSource Source { get; set; }
    public DateTime AssignedAt { get; set; }
    public Roster Roster { get; set; } = null!;
    public RoomSession RoomSession { get; set; } = null!;
    public Staff Staff { get; set; } = null!;
}
