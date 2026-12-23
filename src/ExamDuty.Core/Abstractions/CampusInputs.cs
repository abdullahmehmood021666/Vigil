using ExamDuty.Core.Domain;

namespace ExamDuty.Core.Abstractions;

public sealed record BuildingInput(int Id, string Code, string Name, int FirstRoomNumber, int LastRoomNumber);
public sealed record CampusRoomInput(int Id, string Code, int BuildingId, string RoomType, int NormalCapacity,
    int ExamCapacity, int? DepartmentId, bool IsShared, bool Active, bool IsSynthetic, string? BuildingCode = null);
public sealed record ReservationInput(int RoomId, int? DepartmentId, DateOnly Date, TimeOnly Start,
    TimeOnly End, RoomReservationKind Kind, string Purpose, string? Notes);
public sealed record RoomOption(int Id, string Code, int? ExamCapacity, string Status, int? BuildingId, int? Floor);
