namespace ExamDuty.Core.Domain;

/// <summary>A staff member who may be assigned to invigilation duties.</summary>
public sealed class Staff
{
    public int Id { get; set; }
    public string? UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string EmployeeNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }
    public string? AcademicSourceNote { get; set; }
    public bool InvigilationEligible { get; set; } = true;
    public string? Designation { get; set; }
    public int MaxTotalDuties { get; set; }
    public int? MaxDutiesPerDay { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public ICollection<UnavailablePeriod> UnavailablePeriods { get; } = new List<UnavailablePeriod>();
    public ICollection<DutyAssignment> DutyAssignments { get; } = new List<DutyAssignment>();
}
