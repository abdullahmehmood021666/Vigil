namespace ExamDuty.Core.Abstractions;

public sealed record ExamPeriodInput(string Name, DateOnly StartDate, DateOnly EndDate);

public sealed record ExamSessionInput(
    string CourseCode,
    string CourseTitle,
    DateOnly Date,
    TimeOnly StartTime,
    TimeOnly EndTime);

public sealed record RoomInput(string Name, string? Location);

public sealed record RoomSessionInput(int ExamSessionId, int RoomId, int RequiredInvigilators);

public sealed record ScheduleOverview(
    int? ExamPeriodId,
    string? ExamPeriodName,
    DateOnly? StartDate,
    DateOnly? EndDate,
    IReadOnlyList<ScheduleSessionRow> Sessions,
    IReadOnlyList<ScheduleRoomRow> Rooms,
    IReadOnlyList<ScheduleRoomSessionRow> RoomSessions);

public sealed record ScheduleSessionRow(
    int Id,
    string CourseCode,
    string CourseTitle,
    DateOnly Date,
    TimeOnly StartTime,
    TimeOnly EndTime);

public sealed record ScheduleRoomRow(int Id, string Name, string? Location);

public sealed record ScheduleRoomSessionRow(
    int Id,
    int ExamSessionId,
    string CourseCode,
    DateOnly Date,
    TimeOnly StartTime,
    int RoomId,
    string RoomName,
    int RequiredInvigilators);
