namespace ExamDuty.Core.Rules;

/// <summary>A staff member and the limits relevant to assignment rules.</summary>
/// <param name="Id">The staff identifier.</param>
/// <param name="Name">The staff member's display name.</param>
/// <param name="MaxTotalDuties">The maximum number of duties in this roster.</param>
/// <param name="MaxDutiesPerDay">The optional daily duty limit.</param>
/// <param name="IsActive">Whether this person can receive assignments.</param>
/// <param name="Unavailable">Time intervals when this person cannot work.</param>
public sealed record StaffProfile(
    int Id,
    string Name,
    int MaxTotalDuties,
    int? MaxDutiesPerDay,
    bool IsActive,
    IReadOnlyList<TimeWindow> Unavailable);

/// <summary>A room session that needs one or more staff members.</summary>
/// <param name="RoomSessionId">The identifier for this room in this exam session.</param>
/// <param name="SessionId">The identifier of the exam session.</param>
/// <param name="Window">The date and time of the exam.</param>
/// <param name="Required">The number of staff required.</param>
public sealed record DutySlot(int RoomSessionId, int SessionId, TimeWindow Window, int Required);

/// <summary>An existing staff assignment used when checking a new assignment.</summary>
/// <param name="StaffId">The assigned staff identifier.</param>
/// <param name="RoomSessionId">The assigned room-session identifier.</param>
/// <param name="SessionId">The assigned exam-session identifier.</param>
/// <param name="Window">The date and time of the assigned exam.</param>
public sealed record AssignedDuty(int StaffId, int RoomSessionId, int SessionId, TimeWindow Window);
