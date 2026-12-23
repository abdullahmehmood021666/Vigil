using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

public sealed record RoomImportRow(CampusRoomInput Input, Building? Building, int? Floor, string? Department, IReadOnlyList<string> Errors);

public sealed record RoomImportPreview(IReadOnlyList<RoomImportRow> Rows, string? Error = null)
{
    public int ValidCount => Rows.Count(row => row.Errors.Count == 0);
    public bool CanImport => Error is null && Rows.Count > 0 && ValidCount == Rows.Count;
}

public sealed class CampusService(AppDbContext db, ICurrentUser actor)
{
    public async Task<ServiceResult<int>> SaveBuildingAsync(BuildingInput input, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return Denied();
        }
        var code = input.Code?.Trim().ToUpperInvariant() ?? "";
        var name = input.Name?.Trim() ?? "";
        if (code.Length is < 1 or > 4 || !code.All(char.IsAsciiLetterUpper) || name.Length is < 1 or > 80
            || input.FirstRoomNumber < 101 || input.LastRoomNumber > 999 || input.FirstRoomNumber > input.LastRoomNumber)
        {
            return Fail("InvalidBuilding", "Enter a block code, name and valid room number range.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        if (await db.Buildings.AnyAsync(item => item.Code == code && item.Id != input.Id, ct))
        {
            return Fail("DuplicateBuilding", "This block code already exists.");
        }
        var building = input.Id == 0 ? new Building() : await db.Buildings.FindAsync([input.Id], ct);
        if (building is null)
        {
            return Fail("BuildingNotFound", "The building could not be found.");
        }
        var rooms = await db.Rooms.Where(item => item.BuildingId == input.Id).Select(item => item.Name).ToListAsync(ct);
        if (rooms.Any(room => CampusRoomRules.Floor(code, input.FirstRoomNumber, input.LastRoomNumber, room) is null))
        {
            return Fail("BuildingInUse", "The new range excludes existing room codes.");
        }
        building.Code = code;
        building.Name = name;
        building.FirstRoomNumber = input.FirstRoomNumber;
        building.LastRoomNumber = input.LastRoomNumber;
        if (input.Id == 0)
        {
            db.Buildings.Add(building);
        }
        await SaveChangeAsync("Saved a campus building.", nameof(Building), input.Id, new { code, name }, ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(building.Id);
    }

    public async Task<ServiceResult<int>> SaveRoomAsync(CampusRoomInput input, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return Denied();
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        var result = await ApplyRoomAsync(input, ct);
        if (result.Value is not { } room)
        {
            return Fail(result.Error!.Code, result.Error.Message);
        }
        await SaveChangeAsync("Saved a campus room.", nameof(Room), input.Id, new { room.Name, room.ExamCapacity, room.IsActive }, ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(room.Id);
    }

    public async Task<RoomImportPreview> PreviewRoomsAsync(IReadOnlyList<CampusRoomInput> rooms, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return new([], "Exam operations access is required.");
        }
        if (rooms.Count is < 1 or > 250)
        {
            return new([], $"The file contains {rooms.Count} records. Provide 1–250 new rooms.");
        }

        var buildings = await db.Buildings.AsNoTracking().ToListAsync(ct);
        var buildingsById = buildings.ToDictionary(x => x.Id);
        var buildingsByCode = buildings.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        var departments = await db.Departments.ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var evaluation = await IsEvaluationAsync(db, ct);
        var inputRows = rooms.Select(NormalizeRoom).ToArray();
        var codes = inputRows.Select(x => x.Code).Where(code => code.Length is > 0 and <= 7).Distinct().ToArray();
        var existingCodes = (await db.Rooms.Where(x => codes.Contains(x.Name)).Select(x => x.Name).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var duplicateCodes = inputRows.GroupBy(x => x.Code).Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet();
        var rows = new List<RoomImportRow>(rooms.Count);
        foreach (var input in inputRows)
        {
            var building = string.IsNullOrEmpty(input.BuildingCode)
                ? buildingsById.GetValueOrDefault(input.BuildingId)
                : buildingsByCode.GetValueOrDefault(input.BuildingCode);
            var department = input.DepartmentId is int departmentId ? departments.GetValueOrDefault(departmentId) : null;
            var (floor, errors) = CheckRoom(input, building, department is not null, evaluation);
            if (building is not null && input.BuildingId != 0 && input.BuildingId != building.Id)
            {
                errors.Add("Building code and building ID refer to different records.");
            }
            if (input.Id != 0) { errors.Add("Room imports can only add new rooms. Omit the room ID or use zero."); }
            if (input.Code.Length > 0 && duplicateCodes.Contains(input.Code)) { errors.Add("Duplicate room code in this file."); }
            if (existingCodes.Contains(input.Code)) { errors.Add("This room code already exists."); }
            rows.Add(new(input, building, floor, department, errors));
        }
        return new(rows);
    }

    public async Task<RoomImportPreview> ImportRoomsAsync(IReadOnlyList<CampusRoomInput> rooms, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return new([], "Exam operations access is required.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        var review = await PreviewRoomsAsync(rooms, ct);
        if (!review.CanImport)
        {
            return review;
        }
        foreach (var row in review.Rows)
        {
            var room = new Room();
            SetRoom(room, row.Input, row.Building!, row.Floor!.Value);
            db.Rooms.Add(room);
        }
        await SaveChangeAsync($"Imported {rooms.Count} campus rooms.", nameof(Room), 0, new { Count = rooms.Count }, ct);
        await transaction.CommitAsync(ct);
        return review;
    }

    private async Task<ServiceResult<Room>> ApplyRoomAsync(CampusRoomInput input, CancellationToken ct)
    {
        input = NormalizeRoom(input);
        var building = await db.Buildings.FindAsync([input.BuildingId], ct);
        var departmentExists = input.DepartmentId is int dept && await db.Departments.AnyAsync(item => item.Id == dept, ct);
        var (floor, errors) = CheckRoom(input, building, departmentExists, await IsEvaluationAsync(db, ct));
        if (errors.Count > 0)
        {
            return ServiceResult<Room>.Failure("InvalidRoom", string.Join(" ", errors));
        }
        if (await db.Rooms.AnyAsync(item => item.Name == input.Code && item.Id != input.Id, ct))
        {
            return ServiceResult<Room>.Failure("DuplicateRoom", "This room code already exists.");
        }
        var room = input.Id == 0 ? new Room() : await db.Rooms.FindAsync([input.Id], ct);
        if (room is null)
        {
            return ServiceResult<Room>.Failure("RoomNotFound", "The room could not be found.");
        }
        if (input.Id > 0 && (!input.Active || room.ExamCapacity > input.ExamCapacity || room.RoomType != input.RoomType
            || room.IsShared != input.IsShared || room.DepartmentId != input.DepartmentId)
            && await db.RoomSessions.AnyAsync(item => item.RoomId == input.Id && item.ExamSession.ExamPeriod.IsActive, ct))
        {
            return ServiceResult<Room>.Failure("RoomInUse", "Remove this room from the active examination schedule before restricting it.");
        }
        SetRoom(room, input, building!, floor!.Value);
        if (input.Id == 0)
        {
            db.Rooms.Add(room);
        }
        return ServiceResult<Room>.Success(room);
    }

    private static CampusRoomInput NormalizeRoom(CampusRoomInput input) => input with
    {
        Code = input.Code?.Trim().ToUpperInvariant() ?? "",
        RoomType = input.RoomType?.Trim() ?? "",
        BuildingCode = input.BuildingCode?.Trim()
    };

    private static (int? Floor, List<string> Errors) CheckRoom(CampusRoomInput input, Building? building, bool departmentExists, bool evaluation)
    {
        var errors = new List<string>();
        int? floor = null;
        if (building is null)
        {
            errors.Add("Choose an existing building by code or ID.");
        }
        else
        {
            floor = CampusRoomRules.Floor(building.Code, building.FirstRoomNumber, building.LastRoomNumber, input.Code);
            if (floor is null || (DisplayFloor(building, 0, evaluation) == 1 && CampusRoomRules.EvaluationFloor(building.Code, input.Code) is null))
            {
                errors.Add("The room code is outside this building's supported range.");
                floor = null;
            }
        }
        if (input.RoomType.Length is < 1 or > 40) { errors.Add("Enter a room type of 1–40 characters."); }
        if (!CampusRoomRules.ValidCapacity(input.NormalCapacity, input.ExamCapacity) || input.ExamCapacity > 300)
        {
            errors.Add("Enter positive capacities. Exam seats must be at most 300 and cannot exceed normal seats.");
        }
        if ((!input.IsShared || input.DepartmentId.HasValue) && !departmentExists)
        {
            errors.Add("Choose an existing owning department for a restricted room or omit the department for a shared room.");
        }
        return (floor, errors);
    }

    public static int DisplayFloor(Building building, int floor, bool evaluation) =>
        evaluation && building.Code is "L" or "Q" or "I" ? floor + 1 : floor;

    private static void SetRoom(Room room, CampusRoomInput input, Building building, int floor)
    {
        room.Name = input.Code;
        room.BuildingId = building.Id;
        room.Floor = floor;
        room.Location = building.Name;
        room.RoomType = input.RoomType;
        room.NormalCapacity = input.NormalCapacity;
        room.ExamCapacity = input.ExamCapacity;
        room.DepartmentId = input.DepartmentId;
        room.IsShared = input.IsShared;
        room.IsActive = input.Active;
        room.IsSynthetic = input.IsSynthetic;
    }

    public Task<ServiceResult<int>> ReserveAsync(ReservationInput input, CancellationToken ct) =>
        SaveReservationAsync(null, input, ct);

    public async Task<ServiceResult<int>> SaveReservationAsync(int? id, ReservationInput input, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return Denied();
        }
        var purpose = input.Purpose?.Trim() ?? "";
        if (input.Start >= input.End || input.Date.Year < 2000 || !Enum.IsDefined(input.Kind) || purpose.Length is < 1 or > 100
            || input.Notes?.Length > 250 || (input.Kind == RoomReservationKind.DepartmentBooking && input.DepartmentId is null))
        {
            return Fail("InvalidReservation", "Enter a date, increasing times, reason and any required reserving department.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        if (!await db.Rooms.AnyAsync(item => item.Id == input.RoomId && item.IsActive, ct)
            || (input.DepartmentId is int dept && !await db.Departments.AnyAsync(item => item.Id == dept, ct)))
        {
            return Fail("InvalidReferences", "Choose an active room and a valid department.");
        }
        var examConflict = await db.RoomSessions.Where(x => x.RoomId == input.RoomId && x.ExamSession.Date == input.Date &&
            x.ExamSession.StartTime < input.End && input.Start < x.ExamSession.EndTime)
            .Select(x => new { x.Room.Name, x.ExamSession.CourseCode, x.ExamSession.StartTime, x.ExamSession.EndTime })
            .FirstOrDefaultAsync(ct);
        if (examConflict is not null)
        {
            return Fail("RoomOccupied", $"{examConflict.Name} has {examConflict.CourseCode} on {input.Date:dd MMM yyyy}, {examConflict.StartTime:HH:mm}–{examConflict.EndTime:HH:mm} PKT. Check seating in an editable roster first.");
        }
        if (await db.RoomReservations.AnyAsync(x => x.Id != id && x.RoomId == input.RoomId && x.Date == input.Date &&
            x.StartTime < input.End && input.Start < x.EndTime, ct))
        {
            return Fail("RoomOccupied", "The room has another reservation in the selected interval.");
        }
        var reservation = id is int existingId ? await db.RoomReservations.FindAsync([existingId], ct) : new RoomReservation();
        if (reservation is null)
        {
            return Fail("BookingNotFound", "The reservation no longer exists.");
        }
        var before = new { reservation.RoomId, reservation.DepartmentId, reservation.Date, reservation.StartTime, reservation.EndTime, reservation.Kind, reservation.Purpose };
        reservation.RoomId = input.RoomId;
        reservation.DepartmentId = input.DepartmentId;
        reservation.Date = input.Date;
        reservation.StartTime = input.Start;
        reservation.EndTime = input.End;
        reservation.Kind = input.Kind;
        reservation.Purpose = purpose;
        reservation.Notes = input.Notes?.Trim();
        if (id is null)
        {
            db.RoomReservations.Add(reservation);
        }
        await db.SaveChangesAsync(ct);
        db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.CampusChanged, nameof(RoomReservation), reservation.Id,
            id.HasValue ? "Updated a room reservation." : "Reserved a room.", id.HasValue ? before : null, input));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(reservation.Id);
    }

    public async Task<ServiceResult<int>> RemoveReservationAsync(int id, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return Denied();
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        var item = await db.RoomReservations.FindAsync([id], ct);
        if (item is null)
        {
            return Fail("ReservationMissing", "That reservation was not found.");
        }
        db.RoomReservations.Remove(item);
        await SaveChangeAsync("Removed a room reservation.", nameof(RoomReservation), id,
            new { item.RoomId, item.Date, item.Purpose }, ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(id);
    }

    public async Task<IReadOnlyList<RoomOption>> OptionsAsync(ExamSession exam, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return [];
        }
        var rooms = await db.Rooms.AsNoTracking().OrderBy(item => item.Name).ToListAsync(ct);
        var used = await db.RoomSessions.Where(item => item.ExamSession.Date == exam.Date
            && item.ExamSession.StartTime < exam.EndTime && exam.StartTime < item.ExamSession.EndTime)
            .Select(item => new { item.RoomId, item.ExamSessionId }).ToListAsync(ct);
        var blocked = await db.RoomReservations.Where(item => item.Date == exam.Date && item.StartTime < exam.EndTime && exam.StartTime < item.EndTime)
            .Select(item => new { item.RoomId, item.Kind }).ToListAsync(ct);
        var departments = await db.ExaminationOfferings.Where(item => item.ExamSessionId == exam.Id)
            .Select(item => item.CourseOffering.Course.DepartmentId).Distinct().ToListAsync(ct);
        return rooms.Select(room => new RoomOption(room.Id, room.Name, room.ExamCapacity, !room.IsActive ? "Inactive"
            : used.Any(item => item.RoomId == room.Id && item.ExamSessionId == exam.Id) ? "Assigned to this examination"
            : used.Any(item => item.RoomId == room.Id) ? "Another examination"
            : blocked.Any(item => item.RoomId == room.Id) ? blocked.First(item => item.RoomId == room.Id).Kind switch
            {
                RoomReservationKind.DepartmentBooking => "Reserved by a department",
                RoomReservationKind.AcademicActivity => "Academic activity",
                RoomReservationKind.Maintenance => "Maintenance",
                _ => "Temporary closure"
            }
            : !room.IsShared && (room.DepartmentId is not int dept || departments.Count == 0 || departments.Any(id => id != dept)) ? "Department restricted"
            : exam.RequiredRoomType is not null && !string.Equals(exam.RequiredRoomType, room.RoomType, StringComparison.OrdinalIgnoreCase) ? "Room type mismatch"
            : exam.Students.HasValue && !room.ExamCapacity.HasValue ? "Capacity unknown" : "Available", room.BuildingId, room.Floor)).ToArray();
    }

    public async Task<ServiceResult<int>> ScheduleOfferingAsync(int offeringId, DateOnly date, TimeOnly start, TimeOnly end, CancellationToken ct)
    {
        if (!actor.CanManageExams) { return Denied(); }
        if (start >= end) { return Fail("InvalidTime", "The end time must follow the start time."); }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        var period = await db.ExamPeriods.Include(item => item.Roster).SingleOrDefaultAsync(item => item.IsActive, ct);
        if (period is null || date < period.StartDate || date > period.EndDate || period.Roster?.Status == RosterStatus.Published)
        {
            return Fail("PeriodNotEditable", "Choose a date in an editable active examination period.");
        }
        var offering = await db.CourseOfferings.Include(item => item.Course).Include(item => item.Section)
            .SingleOrDefaultAsync(item => item.Id == offeringId, ct);
        if (offering is null)
        {
            return Fail("OfferingMissing", "Choose an existing course offering.");
        }

        var linked = db.ExaminationOfferings.Where(item => item.ExamSession.ExamPeriodId == period.Id);
        if (await linked.AnyAsync(item => item.CourseOfferingId == offeringId, ct))
        {
            return Fail("AlreadyScheduled", "This offering already has an examination in the active period.");
        }
        if (await linked.AnyAsync(item => item.CourseOffering.SectionId == offering.SectionId && item.ExamSession.Date == date
            && item.ExamSession.StartTime < end && start < item.ExamSession.EndTime, ct))
        {
            return Fail("SectionOverlap", "This class section has another examination during the proposed time.");
        }
        var exam = new ExamSession
        {
            ExamPeriodId = period.Id,
            CourseCode = offering.Course.Code,
            CourseTitle = offering.Course.Title,
            Date = date,
            StartTime = start,
            EndTime = end,
            Students = offering.Section.Students
        };
        exam.Offerings.Add(new ExaminationOffering { CourseOffering = offering });
        db.ExamSessions.Add(exam);
        await db.SaveChangesAsync(ct);
        await SaveChangeAsync($"Scheduled {exam.CourseTitle} for {offering.Section.Code}.", nameof(ExamSession), exam.Id,
            new { Section = offering.Section.Code, date, start, end }, ct);
        if (!await AcademicDutyRules.DraftStillValidAsync(db, ct))
        {
            return Fail("InvalidDuties", "A duty conflicts with the proposed teaching schedule. Replace the duty first.");
        }
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(exam.Id);
    }

    public async Task<ServiceResult<int>> SaveRequirementsAsync(int id, int? students, string? roomType, CancellationToken ct)
    {
        if (!actor.CanManageExams) { return Denied(); }
        roomType = string.IsNullOrWhiteSpace(roomType) ? null : roomType.Trim();
        if (students is <= 0 or > 100000 || roomType?.Length > 40)
        {
            return Fail("InvalidRequirements", "Enter a positive student count and a room type up to 40 characters.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        var exam = await db.ExamSessions.Include(item => item.RoomSessions).ThenInclude(item => item.Room)
            .Include(item => item.ExamPeriod).ThenInclude(item => item.Roster)
            .SingleOrDefaultAsync(item => item.Id == id && item.ExamPeriod.IsActive, ct);
        if (exam is null || exam.ExamPeriod.Roster?.Status == RosterStatus.Published)
        {
            return Fail("ExamNotEditable", "Choose an examination in an editable period.");
        }
        if (roomType is not null && exam.RoomSessions.Any(item => !string.Equals(item.Room.RoomType, roomType, StringComparison.OrdinalIgnoreCase)))
        {
            return Fail("RoomTypeMismatch", "Remove incompatible assigned rooms before changing the required type.");
        }
        if (exam.RoomSessions.Count != 0 && (students is null || students > exam.RoomSessions.Sum(x => x.Room.ExamCapacity)))
        {
            return Fail("InsufficientSeats", "Assign enough examination seats before changing the student count.");
        }
        if (students != exam.Students && exam.RoomSessions.Count != 0 && students.HasValue)
        {
            var remaining = students.Value;
            foreach (var slot in exam.RoomSessions.OrderBy(x => x.Id))
            {
                var seated = Math.Min(remaining, slot.Room.ExamCapacity ?? 0);
                if (seated <= 0 || slot.RequiredInvigilators != CampusRoomRules.Invigilators(seated))
                {
                    return Fail("StaffingMismatch", "Remove the room assignments and allocate again to match the new student count.");
                }
                remaining -= seated;
            }
        }
        var before = new { exam.Students, exam.RequiredRoomType };
        exam.Students = students;
        exam.RequiredRoomType = roomType;
        db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.AcademicChanged, nameof(ExamSession), id,
            $"Updated seating requirements for {exam.CourseTitle}.", before, new { exam.Students, exam.RequiredRoomType }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(id);
    }

    public async Task<ServiceResult<int>> SaveInstructorPolicyAsync(int id, bool reserve, CancellationToken ct)
    {
        if (!actor.CanManageExams) { return Denied(); }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, ct);
        var period = await db.ExamPeriods.Include(item => item.Roster)
            .SingleOrDefaultAsync(item => item.Id == id && item.IsActive, ct);
        if (period is null || period.Roster?.Status == RosterStatus.Published)
        {
            return Fail("PeriodNotEditable", "Choose an editable active period.");
        }
        if (!reserve && await db.TimetableImports.AnyAsync(x => x.ExamPeriodId == id &&
            x.Fingerprint == Persistence.Seeding.FallDataset.Digest, ct))
        {
            return Fail("InstructorReservationRequired", "Teachers are reserved during their papers for the Fall 2026 evaluation.");
        }
        if (period.ReserveInstructors != reserve)
        {
            period.ReserveInstructors = reserve;
            await SaveChangeAsync("Changed instructor availability policy.", nameof(ExamPeriod), id, new { ReserveInstructors = reserve }, ct);
        }
        if (!await AcademicDutyRules.DraftStillValidAsync(db, ct))
        {
            return Fail("InvalidDuties", "A duty conflicts with the proposed teaching schedule. Replace the duty first.");
        }
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(id);
    }

    public static Task<bool> IsEvaluationAsync(AppDbContext db, CancellationToken ct) =>
        db.TimetableImports.AnyAsync(x => x.Fingerprint == Persistence.Seeding.FallDataset.Digest, ct);

    public static Task LockAsync(AppDbContext db, CancellationToken ct) => db.Database.ExecuteSqlRawAsync(
        "DECLARE @result int; EXEC @result = sp_getapplock @Resource = 'Vigil.CampusSchedule', @LockMode = 'Exclusive', @LockOwner = 'Transaction'; IF @result < 0 THROW 50001, 'Campus schedule lock unavailable', 1;", ct);

    internal static Task<bool> ReservedAsync(AppDbContext db, int room, DateOnly date, TimeOnly start, TimeOnly end, CancellationToken ct) =>
        db.RoomReservations.AnyAsync(item => item.RoomId == room && item.Date == date && item.StartTime < end && start < item.EndTime, ct);

    internal static Task<bool> OccupiedAsync(AppDbContext db, int room, DateOnly date, TimeOnly start, TimeOnly end, int? excludedSession, CancellationToken ct) =>
        db.RoomSessions.AnyAsync(item => item.RoomId == room && item.ExamSessionId != excludedSession && item.ExamSession.Date == date
            && item.ExamSession.StartTime < end && start < item.ExamSession.EndTime, ct);

    private Task SaveChangeAsync(string summary, string entity, int id, object after, CancellationToken ct)
    {
        db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.CampusChanged, entity, id, summary, after: after));
        return db.SaveChangesAsync(ct);
    }

    private static ServiceResult<int> Denied() => Fail("Forbidden", "Exam operations access is required.");
    private static ServiceResult<int> Fail(string code, string message) => ServiceResult<int>.Failure(code, message);
}
