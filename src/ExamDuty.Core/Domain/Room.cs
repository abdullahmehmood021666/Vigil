namespace ExamDuty.Core.Domain;

/// <summary>A physical examination room.</summary>
public sealed class Room
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Location { get; set; }
    public bool IsActive { get; set; } = true;
    public int? BuildingId { get; set; }
    public Building? Building { get; set; }
    public int? Floor { get; set; }
    public string? RoomType { get; set; }
    public int? NormalCapacity { get; set; }
    public int? ExamCapacity { get; set; }
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public bool IsShared { get; set; } = true;
    public bool IsSynthetic { get; set; }
    public ICollection<RoomSession> RoomSessions { get; } = new List<RoomSession>();
}
