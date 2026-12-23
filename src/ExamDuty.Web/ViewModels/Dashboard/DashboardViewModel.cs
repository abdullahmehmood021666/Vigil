namespace ExamDuty.Web.ViewModels.Dashboard;

public sealed record DashboardViewModel(
    bool HasActivePeriod,
    string? PeriodName,
    int ExamSessionCount,
    int RoomCount,
    int RequiredInvigilators,
    int AssignedDuties,
    int VacancyCount,
    string? RosterStatus,
    int PublishedVersion,
    int ActiveStaff,
    int StaffWithUnavailability,
    IReadOnlyList<UpcomingExam> Upcoming,
    IReadOnlyList<UpcomingExam> RecentExams,
    IReadOnlyList<DeskActivity> Activity)
{
    public int Coverage => RequiredInvigilators == 0 ? 0 : Math.Clamp((int)((100m * AssignedDuties) / RequiredInvigilators), 0, 100);
}

public sealed record UpcomingExam(string Code, string Title, DateOnly Date, TimeOnly Start, int Rooms);
public sealed record DeskActivity(DateTime At, string Summary);
