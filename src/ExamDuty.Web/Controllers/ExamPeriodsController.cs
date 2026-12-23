using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Web.ViewModels.Schedule;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Route("exam-periods"), Authorize(Policy = "ExamOperations"), AutoValidateAntiforgeryToken]
public sealed class ExamPeriodsController(AppDbContext db, IScheduleSetupService schedule) : Controller
{
    [HttpGet("")]
    public Task<IActionResult> IndexAsync(int? edit, CancellationToken ct) => LoadPageAsync(edit, null, ct);

    [HttpPost("{id:int}/save")]
    public async Task<IActionResult> SaveAsync(int id, ExamPeriodFormViewModel editor, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await schedule.SaveManagedPeriodAsync(id, new(editor.Name, editor.StartDate, editor.EndDate), ct);
            if (result.IsSuccess)
            {
                TempData["StatusMessage"] = id == 0 ? "Examination period created. Activate it when you are ready to schedule exams." : "Examination period updated.";
                return LocalRedirect("/exam-periods");
            }
            ModelState.AddModelError(string.Empty, result.Error!.Message);
        }
        return await LoadPageAsync(id, editor, ct);
    }

    [HttpPost("{id:int}/activate")]
    public Task<IActionResult> ActivateAsync(int id, CancellationToken ct) => SetActiveAsync(id, true, ct);

    [HttpPost("{id:int}/archive")]
    public Task<IActionResult> ArchiveAsync(int id, CancellationToken ct) => SetActiveAsync(id, false, ct);

    private async Task<IActionResult> SetActiveAsync(int id, bool active, CancellationToken ct)
    {
        var result = await schedule.SetPeriodActiveAsync(id, active, ct);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? active ? "Examination period activated." : "Examination period archived. You can activate it again."
            : result.Error!.Message;
        return LocalRedirect("/exam-periods");
    }

    private async Task<IActionResult> LoadPageAsync(int? edit, ExamPeriodFormViewModel? editor, CancellationToken ct)
    {
        var periods = await db.ExamPeriods.AsNoTracking().OrderByDescending(x => x.StartDate).ThenByDescending(x => x.Id)
            .Select(x => new ExamPeriodRow(x.Id, x.Name, x.StartDate, x.EndDate, x.IsActive, x.Roster == null ? 0 : x.Roster.CurrentVersion))
            .ToListAsync(ct);
        if (edit is int id && id != 0)
        {
            var period = periods.Find(x => x.Id == id);
            if (period is null) { return NotFound(); }
            editor ??= new() { Name = period.Name, StartDate = period.StartDate, EndDate = period.EndDate };
        }
        return View("Index", new ExamPeriodsViewModel(periods, edit, editor ?? new()));
    }
}
