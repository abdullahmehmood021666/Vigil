using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Web.ViewModels.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Authorize(Policy = "ExamOperations")]
[Route("roster")]
public sealed class RosterController(AppDbContext db, IRosterAllocationService allocationService, IReplacementService replacements,
    IVacancyAnalysis vacancyAnalysis) : Controller
{
    [HttpGet("")]
    [HttpGet("by-{sortBy:regex(^(staff|date|room)$)}")]
    [ActionName("Index")]
    public async Task<IActionResult> IndexAsync(string? sortBy, string? search, int page, CancellationToken cancellationToken,
        string? tab = null, DateOnly? boardDate = null, TimeOnly? boardStart = null, string? block = null, int? floor = null,
        int? staffDepartment = null, DateOnly? assignmentDate = null, string? assignmentRoom = null, int? assignmentStaff = null)
    {
        var period = await db.ExamPeriods.AsNoTracking()
            .Where(item => item.IsActive)
            .Select(item => new { item.Id, item.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (period is null)
        {
            return View("Empty");
        }

        var rosterHeader = await db.Rosters.AsNoTracking()
            .Where(item => item.ExamPeriodId == period.Id)
            .Select(item => new { item.Id, item.Status, item.CurrentVersion })
            .SingleOrDefaultAsync(cancellationToken);

        ViewData["RosterId"] = rosterHeader?.Id;
        ViewData["RosterVersion"] = rosterHeader?.CurrentVersion;
        var assignmentRows = rosterHeader is null
            ? []
            : await db.DutyAssignments.AsNoTracking()
                .Where(item => item.RosterId == rosterHeader.Id)
                .Select(assignment => new
                {
                    assignment.Id,
                    assignment.StaffId,
                    assignment.Staff.DepartmentId,
                    assignment.Staff.EmployeeNumber,
                    assignment.Source,
                    Room = assignment.RoomSession.Room.Name,
                    StaffName = assignment.Staff.FullName,
                    assignment.RoomSession.ExamSessionId,
                    assignment.RoomSession.ExamSession.CourseCode,
                    assignment.RoomSession.ExamSession.CourseTitle,
                    assignment.RoomSession.ExamSession.Date,
                    assignment.RoomSession.ExamSession.StartTime,
                    assignment.RoomSession.ExamSession.EndTime
                })
                .ToListAsync(cancellationToken);

        var slots = await db.RoomSessions.AsNoTracking()
            .Where(item => item.ExamSession.ExamPeriodId == period.Id)
            .Select(item => new
            {
                item.Id,
                item.RequiredInvigilators,
                Room = item.Room.Name,
                Block = item.Room.Building != null ? item.Room.Building.Code : null,
                item.Room.Floor,
                item.ExamSession.CourseCode,
                item.ExamSession.EndTime,
                item.ExamSession.Date,
                item.ExamSession.StartTime,
                item.ExamSessionId,
                Assigned = item.DutyAssignments.Count(assignment => assignment.Roster.ExamPeriodId == period.Id)
            })
            .ToListAsync(cancellationToken);
        var rooms = await db.RoomSessions.AsNoTracking()
            .Where(item => item.ExamSession.ExamPeriodId == period.Id)
            .Select(item => item.Room.Name)
            .Distinct()
            .OrderBy(name => name)
            .ToListAsync(cancellationToken);
        var assignedStaff = assignmentRows.Select(x => x.StaffId).Distinct().ToArray();
        var staff = await db.Staff.AsNoTracking().Where(item => item.IsActive || assignedStaff.Contains(item.Id))
            .Select(item => new { item.Id, item.FullName, item.DepartmentId, item.EmployeeNumber, item.IsActive }).OrderBy(item => item.FullName).ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);

        sortBy = sortBy is "staff" or "room" ? sortBy : "date";
        search = search?.Trim();
        ViewData["StaffDepartments"] = await db.Departments.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
        ViewData["StaffDepartment"] = staffDepartment;
        ViewData["AssignmentDate"] = assignmentDate;
        ViewData["AssignmentRoom"] = assignmentRoom;
        ViewData["AssignmentStaff"] = assignmentStaff;
        ViewData["AssignmentStaffOptions"] = staff.Select(person =>
            new SelectListItem($"{person.FullName} · {person.EmployeeNumber}", person.Id.ToString(), person.Id == assignmentStaff)).ToArray();
        var filtered = assignmentRows.Where(item =>
            (!assignmentStaff.HasValue || item.StaffId == assignmentStaff) &&
            (!staffDepartment.HasValue || item.DepartmentId == staffDepartment) &&
            (!assignmentDate.HasValue || item.Date == assignmentDate) &&
            (string.IsNullOrWhiteSpace(assignmentRoom) || string.Equals(item.Room, assignmentRoom, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrEmpty(search)
                || item.StaffName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || item.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || item.Room.Contains(search, StringComparison.OrdinalIgnoreCase)
                || item.CourseCode.Contains(search, StringComparison.OrdinalIgnoreCase))).ToArray();
        var sorted = sortBy switch
        {
            "staff" => filtered.OrderBy(item => item.StaffName).ThenBy(item => item.Date).ThenBy(item => item.StartTime),
            "room" => filtered.OrderBy(item => item.Room).ThenBy(item => item.Date).ThenBy(item => item.StartTime),
            _ => filtered.OrderBy(item => item.Date).ThenBy(item => item.StartTime).ThenBy(item => item.Room)
        };
        const int pageSize = 20;
        page = Math.Clamp(page, 1, Math.Max(1, (filtered.Length + pageSize - 1) / pageSize));
        var assignments = sorted.ThenBy(item => item.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new RosterDutyRow(
                item.Id,
                item.CourseCode,
                item.CourseTitle,
                item.Date,
                item.StartTime,
                item.Room,
                item.StaffName,
                item.Source.ToString()))
            .ToArray();
        var vacantSlots = slots.Where(item => item.RequiredInvigilators > item.Assigned).ToArray();
        var reasons = rosterHeader?.Status == RosterStatus.Published
            ? new Dictionary<int, IReadOnlyDictionary<RuleCode, int>>()
            : await vacancyAnalysis.ExplainAsync(period.Id, rosterHeader?.Id, vacantSlots.Select(item => item.Id).ToArray(), cancellationToken);
        var vacancies = vacantSlots
            .OrderBy(item => item.Date)
            .ThenBy(item => item.StartTime)
            .Select(item => new RosterVacancyRow(
                item.CourseCode,
                item.Date,
                item.StartTime,
                item.Room,
                item.RequiredInvigilators - item.Assigned,
                reasons.TryGetValue(item.Id, out var counts) ? counts.OrderBy(x => x.Key).Select(x => $"{Reason(x.Key)} ({x.Value})").ToArray() : []))
            .ToArray();
        var assignmentsByStaff = assignmentRows.ToLookup(item => item.StaffId);
        var workloadRows = staff.Where(x => x.IsActive && (!staffDepartment.HasValue || x.DepartmentId == staffDepartment) &&
            (string.IsNullOrEmpty(search) || x.FullName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
             x.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase))).ToArray();
        var workloadPage = int.TryParse(Request.Query["workloadPage"], out var requestedWorkloadPage)
            ? Math.Clamp(requestedWorkloadPage, 1, Math.Max(1, (workloadRows.Length + 24) / 25)) : 1;
        var showWorkload = tab == "workload";
        ViewData["WorkloadPage"] = workloadPage;
        ViewData["WorkloadCount"] = workloadRows.Length;
        ViewData["StaffWithDuties"] = assignmentsByStaff.Count;
        var workloads = (showWorkload ? workloadRows.Skip((workloadPage - 1) * 25).Take(25) : staff.Where(x => x.IsActive))
            .Select(person => new RosterWorkloadRow(
                person.Id,
                person.FullName,
                assignmentsByStaff[person.Id].Count(),
                assignmentsByStaff[person.Id].Sum(item => (decimal)(item.EndTime - item.StartTime).TotalHours)))
            .ToArray();

        ViewData["RosterTab"] = tab is "board" or "workload" or "vacancies" or "assignments"
            ? tab : Request.Path.StartsWithSegments("/roster") && Request.Path.Value?.StartsWith("/roster/by-", StringComparison.Ordinal) == true
                ? "assignments" : "board";
        var blocks = slots.Where(x => x.Block != null).Select(x => x.Block!).Distinct().Order().ToArray();
        if (block is not null && !blocks.Contains(block)) { block = null; }
        var floors = slots.Where(x => block is not null && x.Block == block && x.Floor != null)
            .Select(x => x.Floor!.Value + 1).Distinct().Order().ToArray();
        if (floor.HasValue && !floors.Contains(floor.Value)) { floor = floors.Length > 0 ? floors[0] : null; }
        ViewData["Blocks"] = blocks;
        ViewData["Floors"] = floors;
        ViewData["Block"] = block;
        ViewData["Floor"] = floor;
        ViewData["BoardDate"] = boardDate;
        ViewData["BoardStart"] = boardStart;
        var boardRows = slots.Where(x =>
                (!boardDate.HasValue || x.Date == boardDate) && (!boardStart.HasValue || x.StartTime == boardStart) &&
                (block is null || x.Block == block) && (!floor.HasValue || x.Floor == floor - 1))
            .GroupBy(item => new { item.Date, item.StartTime, item.EndTime })
            .OrderBy(group => group.Key.Date)
            .ThenBy(group => group.Key.StartTime)
            .Select(group => new RosterBoardRow(
                group.Key.Date,
                group.Key.StartTime,
                group.Key.EndTime,
                group.GroupBy(item => item.Room).ToDictionary(
                    item => item.Key,
                    item => new RosterBoardCell(
                        string.Join(" / ", item.Select(x => x.CourseCode)),
                        item.SelectMany(slot => assignmentRows
                            .Where(assignment => assignment.ExamSessionId == slot.ExamSessionId && assignment.Room == slot.Room)
                            .Select(assignment => assignment.StaffName)).ToArray(),
                        item.Sum(x => Math.Max(0, x.RequiredInvigilators - x.Assigned))))))
            .ToArray();

        return View(new RosterViewModel(
            period.Id,
            period.Name,
            rosterHeader?.Status.ToString() ?? "Not generated",
            rooms,
            boardRows,
            assignments,
            vacancies,
            workloads,
            sortBy,
            search,
            page,
            filtered.Length,
            assignmentRows.Count));
    }

    [HttpPost("reset"), ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetAsync(int rosterId, int version, int count, bool confirmed, CancellationToken ct)
    {
        if (!confirmed || !ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Confirm the draft reset first.";
        }
        else
        {
            var result = await allocationService.ResetAsync(rosterId, version, count, ct);
            TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] =
                result.IsSuccess ? $"Removed {result.Value} draft duties." : result.Error!.Message;
        }
        return LocalRedirect("/roster");
    }

    [HttpPost("generate"), ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateAsync(bool keepExisting, CancellationToken cancellationToken)
    {
        var result = await allocationService.GenerateAsync(keepExisting, cancellationToken);
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess
            ? $"Draft generated with {result.Value!.Assignments.Count} assignments and {result.Value.Vacancies.Sum(item => item.Missing)} vacancies."
            : result.Error!.Message;
        return RedirectToAction("Index");
    }

    private static string Reason(RuleCode code) => code switch
    {
        RuleCode.Overlap => "Time conflict",
        RuleCode.Unavailable => "Unavailable",
        RuleCode.MaxTotalDuties => "Total limit",
        RuleCode.MaxDutiesPerDay => "Daily limit",
        RuleCode.AlreadyInRoom => "Already assigned here",
        _ => "Inactive"
    };

    [HttpGet("replace/{assignmentId:int}"), ActionName("Replace")]
    public async Task<IActionResult> ReplacePageAsync(int assignmentId, CancellationToken cancellationToken, string? candidate, int? department)
    {
        var result = await replacements.GetCandidatesAsync(assignmentId, cancellationToken);
        if (result.IsSuccess)
        {
            ViewData["ReplacementError"] = TempData["ReplacementError"];
            ViewData["ReturnAssignments"] = ReturnAssignments();
            ViewData["OriginQuery"] = ReplacementQuery();
            ViewData["Candidate"] = candidate;
            ViewData["CandidateDepartment"] = department;
            ViewData["Departments"] = await db.Departments.AsNoTracking().OrderBy(x => x.Name).ToListAsync(cancellationToken);
            var data = result.Value!;
            ViewData["HasEligibleReplacement"] = data.Candidates.Any(x => x.Violations.Count == 0);
            return View("Replace", data with
            {
                Candidates = data.Candidates.Where(x => (!department.HasValue || x.DepartmentId == department) &&
                    (string.IsNullOrWhiteSpace(candidate) || x.Name.Contains(candidate.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    x.EmployeeNumber?.Contains(candidate.Trim(), StringComparison.OrdinalIgnoreCase) == true)).ToArray()
            });
        }

        TempData["ErrorMessage"] = result.Error!.Message;
        return LocalRedirect(ReturnAssignments());
    }

    [HttpPost("replace/{assignmentId:int}"), ValidateAntiForgeryToken, ActionName("Replace")]
    public async Task<IActionResult> ReplaceAsync(int assignmentId, int staffId, CancellationToken cancellationToken)
    {
        var result = await replacements.ReplaceAsync(assignmentId, staffId, cancellationToken);
        if (result.IsSuccess)
        {
            TempData["StatusMessage"] = result.Value;
            return LocalRedirect(ReturnAssignments());
        }

        TempData["ReplacementError"] = result.Error!.Message;
        return LocalRedirect($"/roster/replace/{assignmentId}" + QueryString.Create(
            ReplacementQuery().Select(x => new KeyValuePair<string, string?>(x.Key, x.Value))));
    }
    private Dictionary<string, string> ReplacementQuery() =>
        new[] { "originSort", "originSearch", "originPage", "originDate", "originRoom", "originDepartment", "originStaff",
            "originWorkloadPage", "originWorkloadSearch", "candidate", "department" }
            .Where(key => Request.Query[key].Count == 1 && Request.Query[key].ToString().Length <= 120)
            .ToDictionary(key => key, key => Request.Query[key].ToString());

    private string ReturnAssignments()
    {
        var values = ReplacementQuery();
        var origin = values.GetValueOrDefault("originSort") is "room" or "staff" ? values["originSort"] : "date";
        return "/roster/by-" + origin + QueryString.Create("search", values.GetValueOrDefault("originSearch", ""))
            .Add("page", values.GetValueOrDefault("originPage", "1"))
            .Add("assignmentRoom", values.GetValueOrDefault("originRoom", ""))
            .Add("assignmentDate", values.GetValueOrDefault("originDate", ""))
            .Add("staffDepartment", values.GetValueOrDefault("originDepartment", ""))
            .Add("assignmentStaff", values.GetValueOrDefault("originStaff", ""))
            .Add("workloadPage", values.GetValueOrDefault("originWorkloadPage", ""))
            .Add("workloadSearch", values.GetValueOrDefault("originWorkloadSearch", "")) + "#assignment-heading";
    }
}
