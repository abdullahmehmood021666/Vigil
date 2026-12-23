namespace ExamDuty.Core.Abstractions;

public sealed record TimetableDataset(string Name, string DepartmentCode, string DepartmentName, string SourceFile,
    string SourceSha256, string PrintedHeading, string FilenameClassification, string PrintedClassification, string SessionLabel,
    TimeOnly Start, TimeOnly End, string? DepartmentHead, TimetableEntry[] Entries);

public sealed record TimetableEntry(int Page, string Section, DateOnly Date, string Course, string Instructor, string Cell, bool ReviewRequired);

public sealed record TimetablePreview(TimetableDataset Dataset, int Faculty, int Courses, int Sections,
    IReadOnlyList<string> Warnings, IReadOnlyList<TimetableEntry> Selected, bool AlreadyImported);
