namespace ExamDuty.Web.ViewModels.Dashboard;

public sealed record RosterViewModel(
    int ExamPeriodId,
    string ExamPeriodName,
    string Status,
    IReadOnlyList<string> Rooms,
    IReadOnlyList<RosterBoardRow> BoardRows,
    IReadOnlyList<RosterDutyRow> Assignments,
    IReadOnlyList<RosterVacancyRow> Vacancies,
    IReadOnlyList<RosterWorkloadRow> Workloads,
    string SortBy,
    string? Search,
    int Page,
    int FilteredAssignments,
    int TotalAssignments);

public sealed record RosterDutyRow(
    int Id,
    string CourseCode,
    string CourseTitle,
    DateOnly Date,
    TimeOnly StartTime,
    string Room,
    string StaffName,
    string Source);

public sealed record RosterVacancyRow(string CourseCode, DateOnly Date, TimeOnly StartTime, string Room, int Missing,
    IReadOnlyList<string> Reasons);

public sealed record RosterWorkloadRow(int StaffId, string StaffName, int DutyCount, decimal TotalHours);

public sealed record RosterBoardRow(
    DateOnly Date,
    TimeOnly StartTime,
    TimeOnly EndTime,
    IReadOnlyDictionary<string, RosterBoardCell> Rooms);

public sealed record RosterBoardCell(
    string CourseCode,
    IReadOnlyList<string> StaffNames,
    int Missing);
