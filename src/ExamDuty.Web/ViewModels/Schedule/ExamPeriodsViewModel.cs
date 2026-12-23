namespace ExamDuty.Web.ViewModels.Schedule;

public sealed record ExamPeriodsViewModel(IReadOnlyList<ExamPeriodRow> Periods, int? EditId, ExamPeriodFormViewModel Editor);
public sealed record ExamPeriodRow(int Id, string Name, DateOnly StartDate, DateOnly EndDate, bool IsActive, int PublishedVersion);
