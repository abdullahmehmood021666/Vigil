namespace ExamDuty.Core.Domain;

public sealed class Building
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int FirstRoomNumber { get; set; }
    public int LastRoomNumber { get; set; }
}

public enum RoomReservationKind
{
    DepartmentBooking,
    AcademicActivity,
    Maintenance,
    TemporaryClosure
}

public sealed class RoomReservation
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public Room Room { get; set; } = null!;
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public RoomReservationKind Kind { get; set; }
    public string Purpose { get; set; } = "";
    public string? Notes { get; set; }
    public bool IsSynthetic { get; set; }
}
