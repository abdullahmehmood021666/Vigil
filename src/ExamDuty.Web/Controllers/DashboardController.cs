using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Web.ViewModels.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Authorize(Policy = "ExamOperations")]
[Route("dashboard")]
public sealed class DashboardController(AppDbContext context) : Controller
{
    [HttpGet("")]
    [ActionName("Index")]
    public async Task<IActionResult> IndexAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow.AddHours(5);
        var today = DateOnly.FromDateTime(now);
        var currentTime = TimeOnly.FromDateTime(now);
        var inventory = context.Rooms.AsNoTracking().Where(item => item.BuildingId != null);
        ViewData["AcademicSummary"] = new (string Label, int Count, string Link)[]
        {
            ("Academic courses", await context.AcademicCourses.CountAsync(cancellationToken), "/academic/courses"),
            ("Class sections", await context.ClassSections.CountAsync(cancellationToken), "/academic/sections"),
            ("Campus rooms", await inventory.CountAsync(cancellationToken), "/campus"),
            ("Active campus rooms", await inventory.CountAsync(x => x.IsActive, cancellationToken), "/campus"),
            ("Examination periods", await context.ExamPeriods.CountAsync(cancellationToken), "/exam-periods")
        };
        var period = await context.ExamPeriods
            .AsNoTracking()
            .Where(item => item.IsActive)
            .Select(item => new { item.Id, item.Name, item.StartDate, item.EndDate, SessionCount = item.Sessions.Count })
            .SingleOrDefaultAsync(cancellationToken);

        if (period is null)
        {
            return View(new DashboardViewModel(false, null, 0, 0, 0, 0, 0, null, 0, 0, 0, [], [], []));
        }

        var roomCount = await context.RoomSessions
            .AsNoTracking()
            .Where(item => item.ExamSession.ExamPeriodId == period.Id)
            .CountAsync(cancellationToken);
        var requiredCount = await context.RoomSessions
            .AsNoTracking()
            .Where(item => item.ExamSession.ExamPeriodId == period.Id)
            .SumAsync(item => (int?)item.RequiredInvigilators, cancellationToken) ?? 0;
        var roster = await context.Rosters
            .AsNoTracking()
            .Where(item => item.ExamPeriodId == period.Id)
            .Select(item => new { item.Status, item.CurrentVersion, AssignedCount = item.DutyAssignments.Count })
            .SingleOrDefaultAsync(cancellationToken);
        var assignedCount = roster?.AssignedCount ?? 0;
        var activeStaff = context.Staff.AsNoTracking().Where(item => item.IsActive);
        var staffCount = await activeStaff.CountAsync(cancellationToken);
        var limitedStaff = await activeStaff.CountAsync(item => item.UnavailablePeriods.Any(
            window => window.Date >= period.StartDate && window.Date <= period.EndDate), cancellationToken);
        var upcoming = await context.ExamSessions.AsNoTracking()
            .Where(item => item.ExamPeriodId == period.Id && (item.Date > today || (item.Date == today && item.StartTime >= currentTime)))
            .OrderBy(item => item.Date).ThenBy(item => item.StartTime).ThenBy(item => item.Id)
            .Take(4).Select(item => new UpcomingExam(item.CourseCode, item.CourseTitle, item.Date, item.StartTime, item.RoomSessions.Count))
            .ToListAsync(cancellationToken);
        var recentExams = upcoming.Count > 0 ? [] : await context.ExamSessions.AsNoTracking()
            .Where(item => item.ExamPeriodId == period.Id)
            .OrderByDescending(item => item.Date).ThenByDescending(item => item.StartTime).ThenBy(item => item.Id)
            .Take(3).Select(item => new UpcomingExam(item.CourseCode, item.CourseTitle, item.Date, item.StartTime, item.RoomSessions.Count))
            .ToListAsync(cancellationToken);
        var activity = await context.AuditLogs.AsNoTracking()
            .Where(item => item.Action != AuditAction.SystemAccountCreated && item.Action != AuditAction.SystemAccountChanged)
            .OrderByDescending(item => item.Timestamp).ThenByDescending(item => item.Id).Take(4)
            .Select(item => new DeskActivity(item.Timestamp, item.Summary)).ToListAsync(cancellationToken);

        return View(new DashboardViewModel(
            true,
            period.Name,
            period.SessionCount,
            roomCount,
            requiredCount,
            assignedCount,
            Math.Max(0, requiredCount - assignedCount),
            roster?.Status.ToString(),
            roster?.CurrentVersion ?? 0,
            staffCount,
            limitedStaff,
            upcoming,
            recentExams,
            activity));
    }
}
