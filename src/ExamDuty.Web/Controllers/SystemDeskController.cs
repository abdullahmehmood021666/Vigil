using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Web.ViewModels.Account;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Authorize(Policy = "SystemAdministration")]
public sealed class SystemDeskController(ISystemAccounts accounts, AppDbContext db) : Controller
{
    [HttpGet("/system"), HttpGet("/system/users")]
    public async Task<IActionResult> IndexAsync(string? search, int page, CancellationToken cancellationToken)
    {
        var result = await accounts.GetAsync(search, page, cancellationToken);
        ViewData["Search"] = search;
        ViewData["UsersOnly"] = Request.Path == "/system/users";
        if (Request.Path == "/system")
        {
            ViewData["OperationalTotals"] = new (string Label, int Count, string Link)[]
            {
                ("Faculty and staff", await db.Staff.CountAsync(cancellationToken), "/academic/faculty"),
                ("Departments", await db.Departments.CountAsync(cancellationToken), "/academic/departments"),
                ("Campus buildings", await db.Buildings.CountAsync(cancellationToken), "/campus"),
                ("Active campus rooms", await db.Rooms.CountAsync(item => item.IsActive && item.BuildingId != null, cancellationToken), "/campus"),
                ("Active-period exams", await db.ExamSessions.CountAsync(item => item.ExamPeriod.IsActive, cancellationToken), "/campus/allocation"),
                ("Published versions", await db.RosterVersions.CountAsync(cancellationToken), "/versions")
            };
        }
        return result.IsSuccess ? View("Index", result.Value) : Forbid();
    }

    [HttpPost("/system/coordinators"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAsync(CoordinatorProvision form, string? search, int page, bool usersOnly, CancellationToken cancellationToken) =>
        Feedback(ModelState.IsValid
            ? await accounts.CreateCoordinatorAsync(form.Name, form.Email, form.Password, cancellationToken)
            : ServiceResult<bool>.Failure("InvalidInput", "Enter a valid email, display name, and temporary password of 12–128 characters."),
            "Coordinator account created.", search, page, usersOnly, "provision", form);


    [HttpPost("/system/users/{id}/status"), ValidateAntiForgeryToken]
    public async Task<IActionResult> StatusAsync(string id, bool? active, string? search, int page, bool usersOnly, CancellationToken cancellationToken) =>
        Feedback(await accounts.ChangeAsync(id, null, active, cancellationToken), "Account status saved.", search, page, usersOnly, "account-" + id);

    [HttpPost("/system/users/{id}/role"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RoleAsync(string id, string? role, string? search, int page, bool usersOnly, CancellationToken cancellationToken) =>
        Feedback(await accounts.ChangeAsync(id, role, null, cancellationToken), "Account role saved.", search, page, usersOnly, "account-" + id);

    [HttpPost("/system/users/{id}/reset"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetAsync(string id, string? password, string? search, int page, bool usersOnly, CancellationToken ct) =>
        Feedback(await accounts.ResetAsync(id, password ?? "", ct), "Temporary password set. A change is required at next sign-in.", search, page, usersOnly, "account-" + id);

    private IActionResult Feedback(ServiceResult<bool> result, string message, string? search, int page, bool usersOnly, string panel, CoordinatorProvision? form = null)
    {
        if (result.Error?.Code == "Forbidden")
        {
            return Forbid();
        }

        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? message : result.Error!.Message;
        if (search is not null || page > 0 || usersOnly)
        {
            TempData["AccountPanel"] = panel;
        }
        if (!result.IsSuccess && form is not null)
        {
            TempData["CoordinatorName"] = form.Name;
            TempData["CoordinatorEmail"] = form.Email;
        }
        var path = usersOnly ? "/system/users" : "/system";
        if (search is null && page == 0 && !usersOnly)
        {
            return LocalRedirect(path);
        }
        return LocalRedirect(path + QueryString.Create("search", search ?? "").Add("page", Math.Max(page, 1).ToString()) +
            "#" + Uri.EscapeDataString(panel));
    }
}
