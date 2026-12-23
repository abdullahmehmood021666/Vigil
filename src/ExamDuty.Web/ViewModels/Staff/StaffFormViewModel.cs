using System.ComponentModel.DataAnnotations;
using ExamDuty.Core.Abstractions;

namespace ExamDuty.Web.ViewModels.Staff;

public sealed class StaffFormViewModel
{
    public int? Id { get; set; }

    [Range(0, int.MaxValue)] public int? DepartmentId { get; set; }
    public bool? InvigilationEligible { get; set; }
    public bool? IsActive { get; set; }

    [Required, StringLength(100)]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [Required, StringLength(20)]
    [Display(Name = "Employee number")]
    public string EmployeeNumber { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [StringLength(60)]
    public string? Designation { get; set; }

    [Range(0, 50)]
    [Display(Name = "Maximum duties per roster")]
    public int MaxTotalDuties { get; set; } = 10;

    [Range(1, 10)]
    [Display(Name = "Maximum duties per day")]
    public int? MaxDutiesPerDay { get; set; } = 2;
}

public sealed record StaffRowViewModel(
    int Id,
    string FullName,
    string EmployeeNumber,
    string Email,
    string? Designation,
    int MaxTotalDuties,
    int? MaxDutiesPerDay,
    bool IsActive);

public sealed class UnavailabilityFormViewModel
{
    [Required]
    public DateOnly Date { get; set; }

    [Required]
    public TimeOnly StartTime { get; set; }

    [Required]
    public TimeOnly EndTime { get; set; }

    [StringLength(200)]
    public string? Reason { get; set; }
}

public sealed record StaffEditPageViewModel(
    StaffFormViewModel Staff,
    IReadOnlyList<UnavailabilityItem> Unavailability,
    bool CanCreateLogin);
