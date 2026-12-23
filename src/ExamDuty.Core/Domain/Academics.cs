namespace ExamDuty.Core.Domain;

public sealed class Department
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class AcademicSemester
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class AcademicCourse
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
}

public sealed class ClassSection
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public int SemesterId { get; set; }
    public AcademicSemester Semester { get; set; } = null!;
    public string Code { get; set; } = "";
    public int? Students { get; set; }
}

public sealed class CourseOffering
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public AcademicCourse Course { get; set; } = null!;
    public int SectionId { get; set; }
    public ClassSection Section { get; set; } = null!;
    public int InstructorId { get; set; }
    public Staff Instructor { get; set; } = null!;
}

public sealed class ExaminationOffering
{
    public int ExamSessionId { get; set; }
    public ExamSession ExamSession { get; set; } = null!;
    public int CourseOfferingId { get; set; }
    public CourseOffering CourseOffering { get; set; } = null!;
    public int? SourcePage { get; set; }
    public string? SourceCell { get; set; }
}

public sealed class TimetableImport
{
    public int Id { get; set; }
    public int ExamPeriodId { get; set; }
    public ExamPeriod ExamPeriod { get; set; } = null!;
    public string Fingerprint { get; set; } = "";
    public string SourceFile { get; set; } = "";
    public string SourceSha256 { get; set; } = "";
    public string PrintedHeading { get; set; } = "";
    public string FilenameClassification { get; set; } = "";
    public string PrintedClassification { get; set; } = "";
    public string SessionLabel { get; set; } = "";
    public DateTime ImportedAt { get; set; }
}
