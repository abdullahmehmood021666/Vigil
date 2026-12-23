using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Web.ViewModels.Staff;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Authorize(Policy = "ExamOperations")]
[Route("staff")]
public sealed class StaffController(IStaffService staffService, IStaffAccountService accounts, AppDbContext db) : Controller
{
    [HttpGet("")]
    [ActionName("Index")]
    public async Task<IActionResult> IndexAsync(string? search, int page = 1, CancellationToken cancellationToken = default)
    {
        var result = await staffService.ListAsync(search, page, cancellationToken);
        ViewBag.Search = search;
        return View(result);
    }

    [HttpGet("create")]
    [ActionName("Create")]
    public async Task<IActionResult> CreatePageAsync(CancellationToken ct)
    {
        await LoadFormAsync(ct);
        return View("Create", new StaffFormViewModel());
    }

    [HttpPost("create"), ValidateAntiForgeryToken, ActionName("Create")]
    public async Task<IActionResult> CreateAsync(StaffFormViewModel model, CancellationToken cancellationToken)
    {
        await LoadFormAsync(cancellationToken);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await staffService.CreateAsync(ToInput(model), cancellationToken);
        if (!result.IsSuccess)
        {
            AddStaffError(result.Error!.Code, result.Error.Message);
            return View(model);
        }

        TempData["StatusMessage"] = $"Added {result.Value!.FullName}.";
        return LocalRedirect(StaffListUrl());
    }

    [HttpGet("{id:int}/edit")]
    [ActionName("Edit")]
    public async Task<IActionResult> EditAsync(int id, CancellationToken cancellationToken)
    {
        var result = await staffService.GetAsync(id, cancellationToken);
        if (!result.IsSuccess)
        {
            return NotFound();
        }

        var staff = result.Value!;
        var unavailability = await staffService.ListUnavailabilityAsync(id, cancellationToken);
        if (!unavailability.IsSuccess)
        {
            return NotFound();
        }

        await LoadFormAsync(cancellationToken);
        return View(new StaffEditPageViewModel(new StaffFormViewModel
        {
            Id = staff.Id,
            FullName = staff.FullName,
            EmployeeNumber = staff.EmployeeNumber,
            Email = staff.Email,
            Designation = staff.Designation,
            MaxTotalDuties = staff.MaxTotalDuties,
            MaxDutiesPerDay = staff.MaxDutiesPerDay,
            DepartmentId = staff.DepartmentId,
            InvigilationEligible = staff.InvigilationEligible,
            IsActive = staff.IsActive
        }, unavailability.Value!, staff.IsActive && !staff.HasLogin && !string.IsNullOrWhiteSpace(staff.Email)));
    }

    [HttpPost("{id:int}/edit"), ValidateAntiForgeryToken]
    public async Task<IActionResult> EditAsync(int id, StaffFormViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return await RenderInvalidEditAsync(id, model, cancellationToken);
        }

        var result = await staffService.UpdateAsync(id, ToInput(model), cancellationToken);
        if (!result.IsSuccess)
        {
            if (result.Error!.Code == "NotFound")
            {
                return NotFound();
            }

            AddStaffError(result.Error.Code, result.Error.Message);
            return await RenderInvalidEditAsync(id, model, cancellationToken);
        }

        TempData["StatusMessage"] = $"Updated {result.Value!.FullName}.";
        return LocalRedirect(StaffListUrl());
    }

    [HttpPost("{id:int}/deactivate"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeactivateAsync(int id, CancellationToken cancellationToken)
    {
        var result = await staffService.DeactivateAsync(id, cancellationToken);
        if (!result.IsSuccess && result.Error!.Code == "NotFound")
        {
            return NotFound();
        }

        TempData["StatusMessage"] = result.IsSuccess
            ? "Staff member deactivated."
            : result.Error!.Message;
        return LocalRedirect(StaffListUrl());
    }

    [HttpPost("{id:int}/login"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateLoginAsync(int id, string? password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 128)
        {
            TempData["ErrorMessage"] = "Enter a temporary password up to 128 characters.";
        }
        else
        {
            var result = await accounts.CreateAsync(id, password, cancellationToken);
            TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
                ? $"Staff login created for {result.Value}."
                : result.Error!.Message;
        }

        return RedirectToAction("Edit", new { id });
    }

    [HttpPost("{id:int}/login/link"), ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkLoginAsync(int id, CancellationToken cancellationToken)
    {
        var result = await accounts.LinkAsync(id, cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? $"Staff login linked for {result.Value}."
            : result.Error!.Message;
        return RedirectToAction("Edit", new { id });
    }

    private async Task<IActionResult> RenderInvalidEditAsync(int id, StaffFormViewModel model, CancellationToken cancellationToken)
    {
        var staff = await staffService.GetAsync(id, cancellationToken);
        var availability = await staffService.ListUnavailabilityAsync(id, cancellationToken);
        if (!staff.IsSuccess || !availability.IsSuccess)
        {
            return NotFound();
        }

        await LoadFormAsync(cancellationToken);
        model.Id = id;
        return View("Edit", new StaffEditPageViewModel(model, availability.Value!, staff.Value!.IsActive && !staff.Value.HasLogin && !string.IsNullOrWhiteSpace(staff.Value.Email)));
    }

    [HttpPost("{id:int}/availability"), ValidateAntiForgeryToken]
    public async Task<IActionResult> AddUnavailabilityAsync(
        int id,
        UnavailabilityFormViewModel model,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Check the unavailability fields and try again.";
            return RedirectToAction("Edit", new { id });
        }

        var result = await staffService.AddUnavailabilityAsync(id,
            new UnavailabilityInput(model.Date, model.StartTime, model.EndTime, model.Reason), cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? "Unavailable period added."
            : result.Error!.Message;
        return RedirectToAction("Edit", new { id });
    }

    [HttpPost("{id:int}/availability/{unavailabilityId:int}/remove"), ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveUnavailabilityAsync(int id, int unavailabilityId, CancellationToken cancellationToken)
    {
        var result = await staffService.RemoveUnavailabilityAsync(id, unavailabilityId, cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? "Unavailable period removed."
            : result.Error!.Message;
        return RedirectToAction("Edit", new { id });
    }

    private static StaffInput ToInput(StaffFormViewModel model) => new(
        model.FullName,
        model.EmployeeNumber,
        model.Email,
        model.Designation,
        model.MaxTotalDuties,
        model.MaxDutiesPerDay, model.DepartmentId, model.InvigilationEligible, model.IsActive);

    private void AddStaffError(string code, string message) =>
        ModelState.AddModelError(code switch
        {
            "DuplicateEmail" or "LinkedEmail" => nameof(StaffFormViewModel.Email),
            "DuplicateEmployeeNumber" => nameof(StaffFormViewModel.EmployeeNumber),
            _ => string.Empty
        }, message);

    private string StaffListUrl()
    {
        var catalog = Request.Query["origin"] == "faculty";
        var q = Request.Query["search"].ToString();
        return (catalog ? "/academic/faculty" : "/staff") + QueryString.Create(catalog ? "q" : "search", q)
            .Add("page", Request.Query["page"].ToString()).Add("department", Request.Query["department"].ToString());
    }

    private async Task LoadFormAsync(CancellationToken ct)
    {
        ViewData["StaffListUrl"] = StaffListUrl();
        ViewData["Departments"] = await db.Departments.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct);
    }
}
