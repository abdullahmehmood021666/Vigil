namespace ExamDuty.Core.Abstractions;

/// <summary>Staff fields accepted when creating or updating a staff record.</summary>
/// <param name="FullName">The staff member's display name.</param>
/// <param name="EmployeeNumber">The unique institutional staff identifier.</param>
/// <param name="Email">The staff member's email address.</param>
/// <param name="Designation">The optional role or job title.</param>
/// <param name="MaxTotalDuties">The maximum assignments in one roster.</param>
/// <param name="MaxDutiesPerDay">The optional daily assignment limit.</param>
/// <param name="DepartmentId">An optional academic department.</param>
/// <param name="InvigilationEligible">The requested eligibility or null to retain it.</param>
/// <param name="IsActive">The requested directory status or null to retain it.</param>
public sealed record StaffInput(
    string FullName,
    string EmployeeNumber,
    string Email,
    string? Designation,
    int MaxTotalDuties,
    int? MaxDutiesPerDay,
    int? DepartmentId = null,
    bool? InvigilationEligible = null,
    bool? IsActive = null);

/// <summary>A staff row for coordinator lists and detail screens.</summary>
public sealed record StaffListItem(
    int Id,
    string FullName,
    string EmployeeNumber,
    string Email,
    string? Designation,
    int MaxTotalDuties,
    int? MaxDutiesPerDay,
    bool IsActive,
    bool HasLogin,
    int UnavailabilityCount = 0,
    int? DepartmentId = null,
    bool InvigilationEligible = true);

/// <summary>A staff member's unavailable exam interval.</summary>
public sealed record UnavailabilityInput(
    DateOnly Date,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string? Reason);

/// <summary>A persisted unavailability interval displayed to a coordinator.</summary>
public sealed record UnavailabilityItem(
    int Id,
    DateOnly Date,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string? Reason);
