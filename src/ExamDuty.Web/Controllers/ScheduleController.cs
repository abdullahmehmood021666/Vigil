using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Web.ViewModels.Schedule;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Authorize(Policy = "ExamOperations")]
[Route("schedule")]
public sealed class ScheduleController(IScheduleSetupService scheduleService, AppDbContext db) : Controller
{
    [ActionName("Index")]
    [HttpGet("")]
    public async Task<IActionResult> IndexAsync(CancellationToken cancellationToken)
    {
        var result = await scheduleService.GetOverviewAsync(cancellationToken);
        if (!result.IsSuccess)
        {
            return Forbid();
        }

        var model = result.Value!;
        var filters = ReadFilters();
        var text = filters.GetValueOrDefault("q", "");
        var exams = db.ExamSessions.AsNoTracking().Where(x => x.ExamPeriodId == model.ExamPeriodId);
        if (text.Length > 0)
        {
            exams = exams.Where(x => x.CourseCode.Contains(text) || x.CourseTitle.Contains(text));
        }
        var department = int.TryParse(filters.GetValueOrDefault("department"), out var dep) && dep > 0 ? dep : (int?)null;
        var semester = int.TryParse(filters.GetValueOrDefault("semester"), out var sem) && sem > 0 ? sem : (int?)null;
        var section = filters.GetValueOrDefault("section", "");
        if (department.HasValue || semester.HasValue || section.Length > 0)
        {
            exams = exams.Where(x => x.Offerings.Any(link =>
                (!department.HasValue || link.CourseOffering.Section.DepartmentId == department) &&
                (!semester.HasValue || link.CourseOffering.Section.SemesterId == semester) &&
                (section.Length == 0 || link.CourseOffering.Section.Code.Contains(section))));
        }
        if (DateOnly.TryParse(filters.GetValueOrDefault("date"), out var day))
        {
            exams = exams.Where(x => x.Date == day);
        }
        if (TimeOnly.TryParse(filters.GetValueOrDefault("start"), out var start))
        {
            exams = exams.Where(x => x.StartTime == start);
        }

        var count = await exams.CountAsync(cancellationToken);
        var pages = Math.Max(1, (count + 24) / 25);
        var page = int.TryParse(filters.GetValueOrDefault("page"), out var requested) ? Math.Clamp(requested, 1, pages) : 1;
        filters["page"] = page.ToString();
        var ids = await exams.OrderBy(x => x.Date).ThenBy(x => x.StartTime).ThenBy(x => x.Id)
            .Skip((page - 1) * 25).Take(25).Select(x => x.Id).ToArrayAsync(cancellationToken);
        ViewData["Filters"] = filters;
        ViewData["Pages"] = pages;
        ViewData["Count"] = count;
        ViewData["Departments"] = await db.Departments.OrderBy(x => x.Name).Select(x => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(x.Name, x.Id.ToString())).ToListAsync(cancellationToken);
        ViewData["Semesters"] = await db.AcademicSemesters.OrderBy(x => x.Name).Select(x => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(x.Name, x.Id.ToString())).ToListAsync(cancellationToken);
        ViewData["SectionLabels"] = (await db.ExaminationOfferings.Where(x => ids.Contains(x.ExamSessionId))
            .Select(x => new { x.ExamSessionId, x.CourseOffering.Section.Code }).ToListAsync(cancellationToken))
            .ToLookup(x => x.ExamSessionId, x => x.Code);
        return View(model with { Sessions = model.Sessions.Where(x => ids.Contains(x.Id)).ToArray() });
    }

    private Dictionary<string, string> ReadFilters() => new[] { "q", "department", "semester", "section", "date", "start", "page" }
        .Where(x => Request.Query[x].Count == 1 && Request.Query[x].ToString().Length <= 120)
        .ToDictionary(x => x, x => Request.Query[x].ToString().Trim());

    private IActionResult ReturnToSchedule(int id) =>
        LocalRedirect("/schedule" + QueryString.Create(ReadFilters().Select(x =>
            new KeyValuePair<string, string?>(x.Key, x.Value))) + $"#exam-{id}");

    [ActionName("SavePeriod")]
    [HttpPost("period"), ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePeriodAsync(ExamPeriodFormViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Check the exam period fields and try again.";
            return RedirectToAction("Index");
        }

        var result = await scheduleService.SavePeriodAsync(
            new ExamPeriodInput(model.Name, model.StartDate, model.EndDate), cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Exam period saved." : null);
        return RedirectToAction("Index");
    }

    [ActionName("AddSession")]
    [HttpPost("session"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSessionAsync(ExamSessionFormViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Check the exam session fields and try again.";
            return RedirectToAction("Index");
        }

        var result = await scheduleService.AddSessionAsync(new ExamSessionInput(
            model.CourseCode, model.CourseTitle, model.Date, model.StartTime, model.EndTime), cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Exam session added." : null);
        return RedirectToAction("Index");
    }

    [ActionName("UpdateSession")]
    [HttpPost("session/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateSessionAsync(int id, ExamSessionFormViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Check the exam session fields and try again.";
            return ReturnToSchedule(id);
        }

        var result = await scheduleService.UpdateSessionAsync(id, new ExamSessionInput(
            model.CourseCode, model.CourseTitle, model.Date, model.StartTime, model.EndTime), cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Exam session updated." : null);
        return ReturnToSchedule(id);
    }

    [ActionName("RemoveSession")]
    [HttpPost("session/{id:int}/remove"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveSessionAsync(int id, CancellationToken cancellationToken)
    {
        var result = await scheduleService.RemoveSessionAsync(id, cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Exam session removed." : null);
        return ReturnToSchedule(id);
    }

    [ActionName("AddRoom")]
    [HttpPost("room"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AddRoomAsync(RoomFormViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Check the room fields and try again.";
            return RedirectToAction("Index");
        }

        var result = await scheduleService.AddRoomAsync(new RoomInput(model.Name, model.Location), cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Room added." : null);
        return RedirectToAction("Index");
    }

    [ActionName("UpdateRoom")]
    [HttpPost("room/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRoomAsync(int id, RoomFormViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Check the room fields and try again.";
            return RedirectToAction("Index");
        }

        var result = await scheduleService.UpdateRoomAsync(id, new RoomInput(model.Name, model.Location), cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Room updated." : null);
        return RedirectToAction("Index");
    }

    [ActionName("RemoveRoom")]
    [HttpPost("room/{id:int}/remove"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveRoomAsync(int id, CancellationToken cancellationToken)
    {
        var result = await scheduleService.RemoveRoomAsync(id, cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Room removed." : null);
        return RedirectToAction("Index");
    }

    [ActionName("AddRoomSession")]
    [HttpPost("room-session"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AddRoomSessionAsync(RoomSessionFormViewModel model, string? roomCode, CancellationToken cancellationToken)
    {
        if (model.RoomId == 0 && !string.IsNullOrWhiteSpace(roomCode) && roomCode.Length <= 50)
        {
            model.RoomId = await db.Rooms.Where(x => x.Name == roomCode.Trim() && x.IsActive)
                .Select(x => x.Id).SingleOrDefaultAsync(cancellationToken);
            if (model.RoomId > 0)
            {
                ModelState.Remove(nameof(model.RoomId));
            }
        }
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Check the room assignment fields and try again.";
            return LocalRedirect("/campus/allocation");
        }

        var result = await scheduleService.AddRoomSessionAsync(
            new RoomSessionInput(model.ExamSessionId, model.RoomId, model.RequiredInvigilators), cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Room added to the exam session." : null);
        return LocalRedirect("/campus/allocation");
    }

    private void SetFeedback(string? error, string? success)
    {
        if (error is not null)
        {
            TempData["ErrorMessage"] = error;
        }
        else
        {
            TempData["StatusMessage"] = success;
        }
    }

    [HttpPost("room-session/{id:int}"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeRequirementAsync(int id, int? required, bool remove, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || (!remove && required is null))
        {
            TempData["ErrorMessage"] = "Enter the required number of invigilators.";
            return LocalRedirect("/campus/allocation");
        }
        var result = await scheduleService.ChangeRoomRequirementAsync(id, remove ? null : required, cancellationToken);
        SetFeedback(result.Error?.Message, result.IsSuccess ? "Room requirement updated." : null);
        return LocalRedirect("/campus/allocation");
    }
}
