using System.ComponentModel.DataAnnotations;

namespace ExamDuty.Web.ViewModels.Schedule;

public sealed class ExamPeriodFormViewModel
{
    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [DataType(DataType.Date)]
    public DateOnly StartDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [DataType(DataType.Date)]
    public DateOnly EndDate { get; set; } = DateOnly.FromDateTime(DateTime.Today.AddDays(7));
}

public sealed class ExamSessionFormViewModel
{
    [Required, StringLength(20)]
    [Display(Name = "Course code")]
    public string CourseCode { get; set; } = string.Empty;

    [Required, StringLength(120)]
    [Display(Name = "Course title")]
    public string CourseTitle { get; set; } = string.Empty;

    [DataType(DataType.Date)]
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [DataType(DataType.Time)]
    [Display(Name = "Start time")]
    public TimeOnly StartTime { get; set; } = new(9, 0);

    [DataType(DataType.Time)]
    [Display(Name = "End time")]
    public TimeOnly EndTime { get; set; } = new(12, 0);
}

public sealed class RoomFormViewModel
{
    [Required, StringLength(50)]
    public string Name { get; set; } = string.Empty;

    [StringLength(80)]
    public string? Location { get; set; }
}

public sealed class RoomSessionFormViewModel
{
    [Range(1, int.MaxValue)]
    [Display(Name = "Exam session")]
    public int ExamSessionId { get; set; }

    [Range(1, int.MaxValue)]
    public int RoomId { get; set; }

    [Range(1, 10)]
    [Display(Name = "Invigilators required")]
    public int RequiredInvigilators { get; set; } = 1;
}
