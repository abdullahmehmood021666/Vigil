using ExamDuty.Core.Abstractions;

namespace ExamDuty.Web.ViewModels;

public sealed record DutySheetViewModel(string Name, string Period, int Version, IReadOnlyList<SnapshotDuty> Duties,
    IReadOnlyList<DutyNotice> Notices, bool Print, bool OwnSheet, DateTime? PublishedAt, string? Department, IReadOnlyList<TeachingCourse> Teaching);

public sealed record TeachingCourse(string Title, string Section);

public sealed record DutyNotice(int Id, string Message, DateTime CreatedAt);
