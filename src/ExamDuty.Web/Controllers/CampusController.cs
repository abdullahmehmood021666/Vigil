using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Route("campus"), Authorize(Policy = "ExamOperations"), AutoValidateAntiforgeryToken]
public sealed class CampusController(AppDbContext db, CampusService campus, CampusAllocation allocation, CampusAvailability availability,
    IDataProtectionProvider protection, IScheduleSetupService schedule) : Controller
{
    private const int _roomImportFileLimit = 100 * 1024;
    private static readonly JsonSerializerOptions _roomJson = new(JsonSerializerDefaults.Web);
    [HttpGet("grid"), Authorize(Policy = "SystemAdministration")]
    public async Task<IActionResult> GridAsync(string? block, int? level, DateOnly? day, string? session, CancellationToken ct)
    {
        ViewData["RoomGrid"] = await availability.ReadAsync(block, level, day, session, ct);
        return await IndexAsync(null, null, null, null, null, null, null, null, ct);
    }

    [HttpGet("")]
    public async Task<IActionResult> IndexAsync(string? code, int? building, int? floor, int? minimum, bool? active, int? department,
        DateOnly? date, int? exam, CancellationToken ct, string? block = null, int? level = null, DateOnly? day = null, string? session = null)
    {
        if (!ViewData.ContainsKey("RoomGrid"))
        {
            ViewData["RoomGrid"] = await availability.ReadAsync(block, level, day, session, ct, forExamOperations: true);
        }
        var evaluation = await CampusService.IsEvaluationAsync(db, ct);
        ViewData["Evaluation"] = evaluation;
        var query = db.Rooms.AsNoTracking().Include(item => item.Building).Include(item => item.Department).AsQueryable();
        if (!string.IsNullOrWhiteSpace(code)) { query = query.Where(item => item.Name.Contains(code)); }
        if (building is int buildingId) { query = query.Where(item => item.BuildingId == buildingId); }
        if (floor is int floorNumber)
        {
            query = query.Where(item => item.Floor == floorNumber - (evaluation && item.Building != null &&
                (item.Building.Code == "L" || item.Building.Code == "Q" || item.Building.Code == "I") ? 1 : 0));
        }
        if (minimum is int capacity) { query = query.Where(item => item.ExamCapacity >= capacity); }
        if (active is bool status) { query = query.Where(item => item.IsActive == status); }
        if (department is int owner) { query = query.Where(item => item.DepartmentId == owner); }
        var inventoryCount = await query.CountAsync(ct);
        var inventoryPages = Math.Max(1, (inventoryCount + 24) / 25);
        var inventoryPage = int.TryParse(Request.Query["inventoryPage"], out var inventoryRequested) ? inventoryRequested : 1;
        inventoryPage = Math.Clamp(inventoryPage, 1, inventoryPages);
        ViewData["InventoryCount"] = inventoryCount;
        ViewData["InventoryPage"] = inventoryPage;
        ViewData["InventoryPages"] = inventoryPages;
        ViewData["BookingRooms"] = await db.Rooms.Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => x.Name).ToListAsync(ct);
        var rooms = await query.OrderBy(item => item.BuildingId).ThenBy(item => item.Floor).ThenBy(item => item.Name)
            .ThenBy(x => x.Id).Skip((inventoryPage - 1) * 25).Take(25).ToListAsync(ct);
        var reservations = db.RoomReservations.AsNoTracking().Include(item => item.Room).Include(item => item.Department).AsQueryable();
        if (date is DateOnly bookingDay) { reservations = reservations.Where(item => item.Date == bookingDay); }
        if (int.TryParse(Request.Query["reservation"], out var reservation))
        {
            reservations = reservations.Where(x => x.Id == reservation);
        }
        if (int.TryParse(Request.Query["bookingBuilding"], out var bookingBuilding))
        {
            reservations = reservations.Where(x => x.Room.BuildingId == bookingBuilding);
        }
        if (int.TryParse(Request.Query["bookingDepartment"], out var bookingDepartment))
        {
            reservations = reservations.Where(x => x.DepartmentId == bookingDepartment);
        }
        if (Enum.TryParse<RoomReservationKind>(Request.Query["bookingKind"], out var kind) && Enum.IsDefined(kind))
        {
            reservations = reservations.Where(x => x.Kind == kind);
        }
        if (DateOnly.TryParse(Request.Query["bookingFrom"], out var from)) { reservations = reservations.Where(x => x.Date >= from); }
        if (DateOnly.TryParse(Request.Query["bookingTo"], out var to)) { reservations = reservations.Where(x => x.Date <= to); }
        var bookingRoom = Request.Query["bookingRoom"].ToString().Trim();
        if (bookingRoom.Length is > 0 and <= 50) { reservations = reservations.Where(x => x.Room.Name.Contains(bookingRoom)); }
        var reservationCount = await reservations.CountAsync(ct);
        var bookingPage = int.TryParse(Request.Query["bookingPage"], out var requested) ? requested : 1;
        var bookingPages = Math.Max(1, (reservationCount + 24) / 25);
        bookingPage = Math.Clamp(bookingPage, 1, bookingPages);
        ViewData["BookingCount"] = reservationCount;
        ViewData["BookingPage"] = bookingPage;
        ViewData["BookingPages"] = bookingPages;
        ViewData["Reservations"] = await reservations.OrderByDescending(item => item.Date).ThenBy(item => item.StartTime)
            .ThenBy(x => x.Id).Skip((bookingPage - 1) * 25).Take(25).ToListAsync(ct);
        if (exam.HasValue && await db.ExamSessions.AsNoTracking().SingleOrDefaultAsync(item => item.Id == exam, ct) is { } examSession)
        {
            ViewData["Options"] = (await campus.OptionsAsync(examSession, ct)).ToDictionary(item => item.Id);
        }
        else if (date is DateOnly selectedDay)
        {
            var blocks = await db.RoomReservations.Where(item => item.Date == selectedDay).Select(item => item.RoomId).Distinct().ToListAsync(ct);
            var bookings = await db.RoomSessions.Where(item => item.ExamSession.Date == selectedDay).Select(item => item.RoomId).Distinct().ToListAsync(ct);
            ViewData["Options"] = rooms.ToDictionary(item => item.Id, item => new RoomOption(item.Id, item.Name, item.ExamCapacity,
                !item.IsActive ? "Inactive" : blocks.Contains(item.Id) ? "Reservation on this date" :
                bookings.Contains(item.Id) ? "Examination on this date" : "No bookings on this date", item.BuildingId, item.Floor));
        }
        await SetListsAsync(ct);
        return View("Index", rooms);
    }

    [HttpGet("allocation")]
    public async Task<IActionResult> AllocationAsync(string? q, int? exam, int page, string? block, int? level, DateOnly? day, string? session, CancellationToken ct)
    {
        ViewData["RoomTypes"] = await db.Rooms.Where(item => item.RoomType != null && item.IsActive).Select(item => item.RoomType!)
            .Distinct().OrderBy(item => item).ToListAsync(ct);
        ViewData["DraftDuties"] = await db.DutyAssignments.CountAsync(x => x.Roster.ExamPeriod.IsActive, ct);
        ViewData["Published"] = await db.Rosters.AnyAsync(x => x.ExamPeriod.IsActive && x.Status == RosterStatus.Published, ct);
        ViewData["ActivePeriod"] = await db.ExamPeriods.AsNoTracking().SingleOrDefaultAsync(item => item.IsActive, ct);
        ViewData["RoomGrid"] = await availability.ReadAsync(block, level, day, session, ct, forExamOperations: true);
        var activeExams = db.ExamSessions.AsNoTracking().Where(item => item.ExamPeriod.IsActive);
        ViewData["ExamCount"] = await activeExams.CountAsync(ct);
        ViewData["RoomCount"] = await db.RoomSessions.CountAsync(x => x.ExamSession.ExamPeriod.IsActive, ct);
        ViewData["DutyCount"] = await db.RoomSessions.Where(x => x.ExamSession.ExamPeriod.IsActive).SumAsync(x => x.RequiredInvigilators, ct);
        ViewData["Seated"] = await activeExams.CountAsync(x => x.Students > 0 &&
            x.RoomSessions.Sum(room => room.Room.ExamCapacity ?? 0) >= x.Students, ct);
        ViewData["ManualRooms"] = await db.Rooms.Where(x => x.IsActive).OrderBy(x => x.Name).ToListAsync(ct);
        if (exam.HasValue) { activeExams = activeExams.Where(x => x.Id == exam); }
        q = q?.Trim();
        if (!string.IsNullOrEmpty(q))
        {
            activeExams = activeExams.Where(x => x.CourseTitle.Contains(q) || x.CourseCode.Contains(q) ||
                x.RoomSessions.Any(room => room.Room.Name.Contains(q)) || x.Offerings.Any(link => link.CourseOffering.Section.Code.Contains(q)));
        }
        var count = await activeExams.CountAsync(ct);
        var pages = Math.Max(1, (count + 24) / 25);
        page = Math.Clamp(page, 1, pages);
        ViewData["AllocationPages"] = pages;
        ViewData["AllocationPage"] = page;
        ViewData["AllocationMatching"] = count;
        var sessions = await activeExams
            .Include(item => item.RoomSessions).ThenInclude(item => item.Room)
            .Include(item => item.Offerings).ThenInclude(item => item.CourseOffering).ThenInclude(item => item.Section)
            .Include(item => item.Offerings).ThenInclude(item => item.CourseOffering).ThenInclude(item => item.Instructor)
            .AsSplitQuery().OrderBy(item => item.Date).ThenBy(item => item.StartTime).ThenBy(item => item.CourseTitle).ThenBy(item => item.Id)
            .Skip((page - 1) * 25).Take(25).ToListAsync(ct);
        await SetListsAsync(ct);
        ViewData["UnscheduledOfferings"] = await db.CourseOfferings.AsNoTracking()
            .Where(item => !db.ExaminationOfferings.Any(link => link.CourseOfferingId == item.Id && link.ExamSession.ExamPeriod.IsActive))
            .OrderBy(item => item.Course.Title).ThenBy(item => item.Section.Code)
            .Select(item => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(
                item.Course.Title + " · " + item.Section.Code + " · " + item.Instructor.FullName, item.Id.ToString()))
            .ToListAsync(ct);
        return View("Allocation", sessions);
    }

    [HttpPost("activate/{id:int}")]
    public async Task<IActionResult> ActivateAsync(int id, CancellationToken ct) =>
        Feedback(await schedule.SetPeriodActiveAsync(id, true, ct), "Examination period activated.", "/campus/allocation");

    [HttpPost("allocation/{periodId:int}")]
    public async Task<IActionResult> AllocateAsync(int periodId, CancellationToken ct) =>
        Feedback(await allocation.AssignAsync(periodId, ct), "Examination rooms allocated.", "/campus/allocation");

    [HttpPost("allocation/{periodId:int}/change")]
    public async Task<IActionResult> ChangeAllocationAsync(int periodId, string? operation, int? count, bool confirmed, CancellationToken ct)
    {
        var result = await allocation.ChangeAsync(periodId, confirmed && ModelState.IsValid ? operation : null, count, ct);
        return Feedback(result, operation == "reset" ? "Room allocations reset." : "Rooms reallocated.", "/campus/allocation");
    }

    [HttpPost("schedule-offering")]
    public async Task<IActionResult> ScheduleOfferingAsync(int offeringId, DateOnly date, TimeOnly start, TimeOnly end, CancellationToken ct) =>
        Feedback(ModelState.IsValid ? await campus.ScheduleOfferingAsync(offeringId, date, start, end, ct)
            : ServiceResult<int>.Failure("InvalidSchedule", "Choose an offering, date and start and end times."), "Examination scheduled.", "/campus/allocation");

    [HttpPost("requirements/{id:int}")]
    public async Task<IActionResult> RequirementsAsync(int id, int? students, string? roomType, CancellationToken ct) =>
        Feedback(ModelState.IsValid ? await campus.SaveRequirementsAsync(id, students, roomType, ct)
            : ServiceResult<int>.Failure("InvalidRequirements", "Enter a valid student count."), "Examination requirements saved.", "/campus/allocation");

    [HttpPost("instructor-policy/{id:int}")]
    public async Task<IActionResult> InstructorPolicyAsync(int id, bool reserve, CancellationToken ct) =>
        Feedback(await campus.SaveInstructorPolicyAsync(id, reserve, ct), "Instructor availability policy saved.", "/campus/allocation");

    [HttpPost("buildings")]
    public async Task<IActionResult> BuildingAsync(BuildingInput input, CancellationToken ct) =>
        Feedback(await campus.SaveBuildingAsync(input, ct), "Building saved.");

    [HttpPost("rooms")]
    public async Task<IActionResult> RoomAsync(CampusRoomInput input, CancellationToken ct) =>
        Feedback(await campus.SaveRoomAsync(input, ct), "Room saved.");

    [HttpPost("reservations")]
    public async Task<IActionResult> ReservationAsync(ReservationInput input, string? roomCode, string? block, int? level, DateOnly? day, string? session, CancellationToken ct)
    {
        if (input.RoomId == 0 && !string.IsNullOrWhiteSpace(roomCode) && roomCode.Length <= 50)
        {
            var roomId = await db.Rooms.Where(x => x.IsActive && x.Name == roomCode.Trim()).Select(x => x.Id).SingleOrDefaultAsync(ct);
            input = input with { RoomId = roomId };
        }

        return Feedback(ModelState.IsValid ? await campus.ReserveAsync(input, ct)
            : ServiceResult<int>.Failure("InvalidReservation", "Check the reservation fields."), "Reservation saved.",
            GridReturn(block, level, day, session));
    }

    [HttpPost("reservations/{id:int}/edit")]
    public async Task<IActionResult> EditReservationAsync(int id, ReservationInput input, CancellationToken ct) =>
        Feedback(ModelState.IsValid ? await campus.SaveReservationAsync(id, input, ct)
            : ServiceResult<int>.Failure("InvalidReservation", "Check the reservation details."), "Reservation updated.", $"/campus?reservation={id}#reservation-{id}");

    [HttpPost("reservations/{id:int}/remove")]
    public async Task<IActionResult> RemoveReservationAsync(int id, string? block, int? level, DateOnly? day, string? session, CancellationToken ct) =>
        Feedback(await campus.RemoveReservationAsync(id, ct), "Reservation removed.", GridReturn(block, level, day, session));

    private string GridReturn(string? block, int? level, DateOnly? day, string? session)
    {
        if (string.IsNullOrEmpty(block) || block.Length > 4)
        {
            return "/campus#reservations";
        }
        return "/campus" + QueryString.Create("block", block).Add("level", level?.ToString() ?? "")
            .Add("day", day?.ToString("yyyy-MM-dd") ?? "").Add("session", session ?? "") + "#availability";
    }

    [HttpPost("rooms/import"), RequestSizeLimit(_roomImportFileLimit + 8 * 1024)]
    public async Task<IActionResult> PreviewRoomsAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is not { Length: > 0 and <= _roomImportFileLimit } ||
            !string.Equals(Path.GetExtension(file.FileName), ".json", StringComparison.OrdinalIgnoreCase))
        {
            return await RoomImportViewAsync(new([], "Choose a room JSON file up to 100 KB."), ct);
        }
        using var reader = new StreamReader(file.OpenReadStream());
        var json = await reader.ReadToEndAsync(ct);
        if (ReadRoomJson(json) is not { } input)
        {
            return await RoomImportViewAsync(new([], "The file does not contain a valid JSON array of room records."), ct);
        }
        var preview = await campus.PreviewRoomsAsync(input, ct);
        if (preview.CanImport)
        {
            ViewData["RoomImportToken"] = RoomImportProtector().Protect(json, TimeSpan.FromMinutes(15));
        }
        return await RoomImportViewAsync(preview, ct);
    }

    [HttpPost("rooms/import/confirm"), RequestSizeLimit(160 * 1024), RequestFormLimits(ValueLengthLimit = 150 * 1024)]
    public async Task<IActionResult> ConfirmRoomsAsync(string? previewToken, CancellationToken ct)
    {
        CampusRoomInput[]? input = null;
        if (!string.IsNullOrEmpty(previewToken))
        {
            try { input = ReadRoomJson(RoomImportProtector().Unprotect(previewToken)); }
            catch (CryptographicException) { }
        }
        if (input is null)
        {
            return await RoomImportViewAsync(new([], "This preview is unavailable or expired. Upload the file again."), ct);
        }
        var result = await campus.ImportRoomsAsync(input, ct);
        if (!result.CanImport)
        {
            return await RoomImportViewAsync(result, ct);
        }
        TempData["StatusMessage"] = result.ValidCount == 1 ? "Imported 1 room." : $"Imported {result.ValidCount} rooms.";
        return LocalRedirect("/campus#inventory");
    }

    private static CampusRoomInput[]? ReadRoomJson(string json)
    {
        try
        {
            var rooms = JsonSerializer.Deserialize<CampusRoomInput[]>(json, _roomJson);
            return rooms?.All(item => item is not null) == true ? rooms : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private ITimeLimitedDataProtector RoomImportProtector() =>
        protection.CreateProtector("Vigil.Campus.RoomImport", User.FindFirstValue(ClaimTypes.NameIdentifier)!).ToTimeLimitedDataProtector();

    private Task<IActionResult> RoomImportViewAsync(RoomImportPreview preview, CancellationToken ct)
    {
        ViewData["RoomImportPreview"] = preview;
        return IndexAsync(null, null, null, null, null, null, null, null, ct);
    }

    private async Task SetListsAsync(CancellationToken ct)
    {
        ViewData["Buildings"] = await db.Buildings.AsNoTracking().OrderBy(item => item.Code).ToListAsync(ct);
        ViewData["Departments"] = await db.Departments.AsNoTracking().OrderBy(item => item.Name).ToListAsync(ct);
    }

    private IActionResult Feedback(ServiceResult<int> result, string message, string redirect = "/campus")
    {
        TempData[result.IsSuccess ? "StatusMessage" : "ErrorMessage"] = result.IsSuccess ? message : result.Error!.Message;
        return LocalRedirect(redirect);
    }
}
