using ExamDuty.Core.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ExamDuty.Web.Controllers;

[Authorize(Policy = "ExamOperations")]
public sealed class VersionsController(IPublishService publishing) : Controller
{
    [HttpGet("versions"), HttpGet("publish"), ActionName("Index")]
    public async Task<IActionResult> IndexAsync(CancellationToken cancellationToken, string? returnUrl, int? periodId)
    {
        if (!ModelState.IsValid) { return BadRequest(); }
        ViewData["ReturnAssignments"] = AssignmentReturn(returnUrl);
        var result = await publishing.ListAsync(cancellationToken, periodId);
        return result.IsSuccess ? View("Index", result.Value) : result.Error!.Code == "PeriodNotFound" ? NotFound() : Forbid();
    }

    [HttpPost("publish"), ValidateAntiForgeryToken]
    public async Task<IActionResult> PublishAsync(string? note, bool confirmVacancies, CancellationToken cancellationToken, int? periodId)
    {
        if (!ModelState.IsValid) { return BadRequest(); }
        var result = await publishing.PublishAsync(note, confirmVacancies, cancellationToken, periodId);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? $"Version {result.Value} published." : result.Error!.Message;
        return LocalRedirect(PeriodHistory(periodId));
    }

    [HttpPost("publish/revise"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ReviseAsync(CancellationToken cancellationToken, string? returnUrl, int? periodId)
    {
        if (!ModelState.IsValid) { return BadRequest(); }
        var result = await publishing.StartRevisionAsync(cancellationToken, periodId);
        if (result.IsSuccess)
        {
            TempData["StatusMessage"] = "Revision started. Staff still see the latest published version.";
            return LocalRedirect(AssignmentReturn(returnUrl) ?? "/roster");
        }
        TempData["ErrorMessage"] = result.Error!.Message;
        return LocalRedirect(PeriodHistory(periodId));
    }

    [HttpGet("versions/{number:int}")]
    public async Task<IActionResult> DetailsAsync(int number, CancellationToken cancellationToken, int? periodId)
    {
        if (!ModelState.IsValid) { return BadRequest(); }
        ViewData["PeriodHistory"] = PeriodHistory(periodId);
        var result = await publishing.GetAsync(number, cancellationToken, periodId);
        return result.IsSuccess ? View("Details", result.Value) : NotFound();
    }

    [HttpGet("versions/compare")]
    public async Task<IActionResult> CompareAsync(int from, int to, CancellationToken cancellationToken, int? periodId)
    {
        if (!ModelState.IsValid) { return BadRequest(); }
        ViewData["PeriodHistory"] = PeriodHistory(periodId);
        var result = await publishing.CompareAsync(from, to, cancellationToken, periodId);
        if (result.IsSuccess)
        {
            return View("Compare", result.Value);
        }
        TempData["ErrorMessage"] = result.Error!.Message;
        return LocalRedirect(PeriodHistory(periodId));
    }

    private static string PeriodHistory(int? periodId) => periodId.HasValue ? $"/versions?periodId={periodId}" : "/versions";

    private string? AssignmentReturn(string? url) =>
        url is { Length: <= 2048 } && Url.IsLocalUrl(url) &&
        url.Split('?', '#')[0] is "/roster/by-date" or "/roster/by-staff" or "/roster/by-room" ? url : null;
}
