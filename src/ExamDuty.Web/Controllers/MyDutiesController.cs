using System.Security.Claims;
using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

public sealed class MyDutiesController(AppDbContext db) : Controller
{
    [Authorize(Roles = RoleNames.Staff), HttpGet("my-duties"), HttpGet("my-duties/print")]
    public async Task<IActionResult> MineAsync(CancellationToken cancellationToken)
    {
        var staffId = await ResolveStaffAsync(cancellationToken);
        return staffId.HasValue ? await SheetAsync(staffId.Value, true, cancellationToken) : Forbid();
    }

    [Authorize(Policy = "ExamOperations"), HttpGet("staff/{staffId:int}/duties")]
    public Task<IActionResult> StaffSheetAsync(int staffId, CancellationToken cancellationToken) => SheetAsync(staffId, false, cancellationToken);

    [Authorize(Roles = RoleNames.Staff), HttpGet("my-duties/export.csv")]
    public async Task<IActionResult> ExportAsync(CancellationToken cancellationToken)
    {
        var staffId = await ResolveStaffAsync(cancellationToken);
        if (staffId is null)
        {
            return Forbid();
        }

        var duties = await ReadPublishedDuties(staffId.Value).ToListAsync(cancellationToken);
        return File(ExportController.EncodeDuties(duties), "text/csv; charset=utf-8", "vigil-my-duties.csv");
    }

    [Authorize(Roles = RoleNames.Staff), HttpPost("my-duties/notices/{id:int}/read"), ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkReadAsync(int id, CancellationToken cancellationToken)
    {
        var staffId = await ResolveStaffAsync(cancellationToken);
        if (!staffId.HasValue)
        {
            return Forbid();
        }

        var notice = await db.Notifications.SingleOrDefaultAsync(item => item.Id == id && item.StaffId == staffId, cancellationToken);
        if (notice is null)
        {
            return NotFound();
        }

        notice.ReadAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return LocalRedirect("/my-duties");
    }

    private async Task<IActionResult> SheetAsync(int staffId, bool ownSheet, CancellationToken cancellationToken)
    {
        var profile = await db.Staff.AsNoTracking().Where(item => item.Id == staffId)
            .Select(item => new { item.FullName, Department = item.Department == null ? null : item.Department.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (profile is null)
        {
            return NotFound();
        }
        var version = await db.Rosters.AsNoTracking().Where(item => item.ExamPeriod.IsActive && item.CurrentVersion > 0)
            .SelectMany(item => item.Versions.Where(version => version.VersionNumber == item.CurrentVersion))
            .Select(item => new { item.Id, item.VersionNumber, item.Roster.ExamPeriod.Name, item.PublishedAt }).SingleOrDefaultAsync(cancellationToken);
        var duties = version is null ? [] : await ReadPublishedDuties(staffId, version.Id).ToListAsync(cancellationToken);
        var notices = !ownSheet ? [] : await db.Notifications.AsNoTracking().Where(item => item.StaffId == staffId && item.ReadAt == null)
            .OrderByDescending(item => item.CreatedAt).Take(20).Select(item => new DutyNotice(item.Id, item.Message, item.CreatedAt))
            .ToListAsync(cancellationToken);
        var teaching = !ownSheet ? [] : await db.CourseOfferings.AsNoTracking().Where(item => item.InstructorId == staffId)
            .OrderBy(item => item.Course.Title).ThenBy(item => item.Section.Code)
            .Select(item => new TeachingCourse(item.Course.Title, item.Section.Code)).ToListAsync(cancellationToken);
        return View("Sheet", new DutySheetViewModel(profile.FullName, version?.Name ?? "Exam period", version?.VersionNumber ?? 0, duties,
            notices, Request.Path.Value?.EndsWith("/print", StringComparison.OrdinalIgnoreCase) == true, ownSheet, version?.PublishedAt, profile.Department, teaching));
    }

    private IQueryable<SnapshotDuty> ReadPublishedDuties(int staffId, int? versionId = null)
    {
        var duties = db.PublishedDuties.AsNoTracking().Where(item => item.StaffId == staffId);
        duties = versionId.HasValue ? duties.Where(item => item.RosterVersionId == versionId.Value) : duties.Where(item =>
            item.RosterVersion.Roster.ExamPeriod.IsActive && item.RosterVersion.VersionNumber == item.RosterVersion.Roster.CurrentVersion);
        return duties.OrderBy(item => item.Date).ThenBy(item => item.StartTime).ThenBy(item => item.RoomName)
            .Select(item => new SnapshotDuty(item.StaffId, item.StaffName, item.EmployeeNumber, item.CourseCode, item.CourseTitle,
                item.RoomName, item.Date, item.StartTime, item.EndTime, item.Hours));
    }

    private Task<int?> ResolveStaffAsync(CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return string.IsNullOrEmpty(userId) ? Task.FromResult<int?>(null) : db.Staff.AsNoTracking()
            .Where(item => item.IsActive && item.UserId == userId).Select(item => (int?)item.Id).SingleOrDefaultAsync(cancellationToken);
    }
}
