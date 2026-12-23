using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

/// <summary>Applies coordinator-checked schedule setup changes using async EF queries.</summary>
public sealed class ScheduleSetupService(AppDbContext db, ICurrentUser currentUser) : IScheduleSetupService
{
    public async Task<ServiceResult<ScheduleOverview>> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }

        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    public async Task<ServiceResult<ScheduleOverview>> SavePeriodAsync(
        ExamPeriodInput input,
        CancellationToken cancellationToken = default)
    {
        var result = await SavePeriodRecordAsync(null, input, cancellationToken);
        return result.IsSuccess
            ? ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken))
            : Fail(result.Error!.Code, result.Error.Message);
    }

    public Task<ServiceResult<int>> SaveManagedPeriodAsync(int id, ExamPeriodInput input, CancellationToken cancellationToken) =>
        SavePeriodRecordAsync(id, input, cancellationToken);

    private async Task<ServiceResult<int>> SavePeriodRecordAsync(int? id, ExamPeriodInput input, CancellationToken cancellationToken)
    {
        if (!currentUser.CanManageExams)
        {
            return PeriodFailure("Forbidden", "Exam operations access is required.");
        }

        var name = input.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
        {
            return PeriodFailure("InvalidPeriodName", "Enter an exam period name up to 100 characters long.");
        }

        if (input.EndDate < input.StartDate)
        {
            return PeriodFailure("InvalidPeriodDates", "The end date must be on or after the start date.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var period = id == 0 ? null : await db.ExamPeriods.Include(item => item.Roster)
            .SingleOrDefaultAsync(item => id.HasValue ? item.Id == id : item.IsActive, cancellationToken);
        if (id is not (null or 0) && period is null)
        {
            return PeriodFailure("PeriodNotFound", "That examination period could not be found.");
        }
        if (period?.Roster?.Status == RosterStatus.Published)
        {
            return PeriodFailure("PeriodNotEditable", "Activate the period and start a roster revision before changing its published schedule.");
        }
        if (period is not null && await db.ExamSessions.AnyAsync(item => item.ExamPeriodId == period.Id
                && (item.Date < input.StartDate || item.Date > input.EndDate), cancellationToken))
        {
            return PeriodFailure("SessionsOutsidePeriod", "The exam period must contain all existing sessions.");
        }
        var before = period is null ? null : new { period.Name, period.StartDate, period.EndDate };
        if (period is null)
        {
            period = new ExamPeriod { IsActive = id is null };
            db.ExamPeriods.Add(period);
        }

        period.Name = name;
        period.StartDate = input.StartDate;
        period.EndDate = input.EndDate;
        await db.SaveChangesAsync(cancellationToken);
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.SessionChanged, nameof(ExamPeriod), period.Id,
            before is null ? $"Created examination period {name}." : $"Edited examination period {name}.",
            before, new { period.Name, period.StartDate, period.EndDate }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<int>.Success(period.Id);
    }

    public async Task<ServiceResult<int>> SetPeriodActiveAsync(int id, bool active, CancellationToken cancellationToken)
    {
        if (!currentUser.CanManageExams)
        {
            return PeriodFailure("Forbidden", "Exam operations access is required.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var period = await db.ExamPeriods.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (period is null)
        {
            return PeriodFailure("PeriodNotFound", "That examination period could not be found.");
        }
        if (period.IsActive == active)
        {
            return ServiceResult<int>.Success(id);
        }

        var previous = active ? await db.ExamPeriods.SingleOrDefaultAsync(item => item.IsActive, cancellationToken) : period;
        if (active && previous is not null)
        {
            previous.IsActive = false;
            await db.SaveChangesAsync(cancellationToken);
        }
        period.IsActive = active;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.SessionChanged, nameof(ExamPeriod), id,
            active ? $"Activated examination period {period.Name}." : $"Archived examination period {period.Name}.",
            before: new { ActivePeriodId = previous?.Id }, after: new { ActivePeriodId = active ? (int?)id : null }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<int>.Success(id);
    }

    private static ServiceResult<int> PeriodFailure(string code, string message) => ServiceResult<int>.Failure(code, message);

    public async Task<ServiceResult<ScheduleOverview>> AddSessionAsync(
        ExamSessionInput input,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }

        var courseCode = input.CourseCode.Trim();
        var courseTitle = input.CourseTitle.Trim();
        if (string.IsNullOrWhiteSpace(courseCode) || courseCode.Length > 20 ||
            string.IsNullOrWhiteSpace(courseTitle) || courseTitle.Length > 120)
        {
            return Fail("InvalidCourse", "Enter a course code up to 20 characters and title up to 120 characters.");
        }

        if (input.EndTime <= input.StartTime)
        {
            return Fail("InvalidSessionTime", "Exam end time must be later than start time.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        if (await IsPublishedAsync(cancellationToken))
        {
            return Fail("PeriodNotEditable", "Start a roster revision before changing a published schedule.");
        }
        var period = await db.ExamPeriods.SingleOrDefaultAsync(item => item.IsActive, cancellationToken);
        if (period is null)
        {
            return Fail("NoActivePeriod", "Create an exam period before adding sessions.");
        }

        if (input.Date < period.StartDate || input.Date > period.EndDate)
        {
            return Fail("SessionOutsidePeriod", "Exam date must fall within the active period.");
        }

        if (await db.ExamSessions.AnyAsync(item => item.ExamPeriodId == period.Id && item.CourseCode == courseCode, cancellationToken))
        {
            return Fail("DuplicateCourseCode", "That course code already exists in this exam period.");
        }

        var newSession = new ExamSession
        {
            ExamPeriodId = period.Id,
            CourseCode = courseCode,
            CourseTitle = courseTitle,
            Date = input.Date,
            StartTime = input.StartTime,
            EndTime = input.EndTime
        };
        db.ExamSessions.Add(newSession);
        await db.SaveChangesAsync(cancellationToken);
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.SessionChanged, nameof(ExamSession), newSession.Id,
            "Added an exam session.", after: input));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    public async Task<ServiceResult<ScheduleOverview>> UpdateSessionAsync(
        int sessionId,
        ExamSessionInput input,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }

        var validation = ValidateSession(input);
        if (validation is not null)
        {
            return validation;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        if (await IsPublishedAsync(cancellationToken))
        {
            return Fail("PeriodNotEditable", "Start a roster revision before changing a published schedule.");
        }
        var period = await db.ExamPeriods.Include(item => item.Roster).SingleOrDefaultAsync(item => item.IsActive, cancellationToken);
        if (period is null)
        {
            return Fail("NoActivePeriod", "Create an exam period before editing sessions.");
        }

        if (input.Date < period.StartDate || input.Date > period.EndDate)
        {
            return Fail("SessionOutsidePeriod", "Exam date must fall within the active period.");
        }

        var session = await db.ExamSessions.SingleOrDefaultAsync(
            item => item.Id == sessionId && item.ExamPeriodId == period.Id,
            cancellationToken);
        if (session is null)
        {
            return Fail("SessionNotFound", "The exam session was not found in the active period.");
        }

        var courseCode = input.CourseCode.Trim();
        if (!string.Equals(courseCode, session.CourseCode, StringComparison.OrdinalIgnoreCase) && await db.ExamSessions.AnyAsync(
                item => item.ExamPeriodId == period.Id && item.Id != sessionId && item.CourseCode == courseCode,
                cancellationToken))
        {
            return Fail("DuplicateCourseCode", "That course code already exists in this exam period.");
        }

        var rooms = db.RoomSessions.Where(item => item.ExamSessionId == sessionId).Select(item => item.RoomId);
        var scheduleChanged = session.Date != input.Date || session.StartTime != input.StartTime || session.EndTime != input.EndTime;
        var sections = db.ExaminationOfferings.Where(item => item.ExamSessionId == sessionId).Select(item => item.CourseOffering.SectionId);
        if (await sections.AnyAsync(cancellationToken))
        {
            if (scheduleChanged && await db.ExaminationOfferings.AnyAsync(item => item.ExamSessionId != sessionId
                && item.ExamSession.ExamPeriodId == period.Id && sections.Contains(item.CourseOffering.SectionId)
                && item.ExamSession.Date == input.Date && item.ExamSession.StartTime < input.EndTime
                && input.StartTime < item.ExamSession.EndTime, cancellationToken))
            {
                return Fail("SectionOverlap", "A linked class section has another examination during the proposed time.");
            }
        }
        if (scheduleChanged && await db.RoomReservations.AnyAsync(item => rooms.Contains(item.RoomId) && item.Date == input.Date
            && item.StartTime < input.EndTime && input.StartTime < item.EndTime, cancellationToken))
        {
            return Fail("RoomReserved", "An assigned room is reserved during the proposed time.");
        }
        if (scheduleChanged && await db.RoomSessions.AnyAsync(item => item.ExamSessionId != sessionId
                && rooms.Contains(item.RoomId) && item.ExamSession.Date == input.Date
                && item.ExamSession.StartTime < input.EndTime && input.StartTime < item.ExamSession.EndTime, cancellationToken))
        {
            return Fail("RoomOverlap", "An assigned room already has another exam during that time.");
        }

        if (scheduleChanged && session.Students is int students &&
            (await db.RoomSessions.AnyAsync(x => x.ExamSessionId == sessionId, cancellationToken) &&
            (await db.RoomSessions.Where(x => x.ExamSessionId == sessionId).SumAsync(x => x.Room.ExamCapacity, cancellationToken) < students ||
            await db.RoomSessions.AnyAsync(x => x.ExamSessionId == sessionId && (!x.Room.IsActive ||
                (session.RequiredRoomType != null && x.Room.RoomType != session.RequiredRoomType) ||
                (!x.Room.IsShared && db.ExaminationOfferings.Any(y => y.ExamSessionId == sessionId &&
                    y.CourseOffering.Course.DepartmentId != x.Room.DepartmentId))), cancellationToken))))
        {
            return Fail("InvalidSeating", "Review room access, type and examination seats before moving this paper.");
        }

        var before = new { session.CourseCode, session.CourseTitle, session.Date, session.StartTime, session.EndTime };
        session.CourseCode = courseCode;
        session.CourseTitle = input.CourseTitle.Trim();
        session.Date = input.Date;
        session.StartTime = input.StartTime;
        session.EndTime = input.EndTime;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.SessionChanged, nameof(ExamSession), session.Id,
            "Updated an exam session.", before, new { session.CourseCode, session.CourseTitle, session.Date, session.StartTime, session.EndTime }));
        await db.SaveChangesAsync(cancellationToken);
        if (scheduleChanged && !await AcademicDutyRules.DraftStillValidAsync(db, cancellationToken))
        {
            return Fail("InvalidDuties", "This time conflicts with teaching, availability or duty limits. Replace affected duties or choose another time.");
        }
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    public async Task<ServiceResult<ScheduleOverview>> RemoveSessionAsync(
        int sessionId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        if (await IsPublishedAsync(cancellationToken))
        {
            return Fail("PeriodNotEditable", "Start a roster revision before changing a published schedule.");
        }
        var period = await db.ExamPeriods.SingleOrDefaultAsync(item => item.IsActive, cancellationToken);
        var session = period is null ? null : await db.ExamSessions
            .SingleOrDefaultAsync(item => item.Id == sessionId && item.ExamPeriodId == period.Id, cancellationToken);
        if (session is null)
        {
            return Fail("SessionNotFound", "The exam session was not found in the active period.");
        }

        if (await db.ExaminationOfferings.AnyAsync(x => x.ExamSessionId == sessionId, cancellationToken))
        {
            return Fail("LinkedExam", "This examination is linked to an academic offering and its source. Edit its schedule instead.");
        }

        if (await db.RoomSessions.AnyAsync(item => item.ExamSessionId == sessionId && item.DutyAssignments.Any(), cancellationToken))
        {
            return Fail("SessionHasAssignments", "Remove its roster assignments before deleting this exam session.");
        }

        var roomSessions = await db.RoomSessions.Where(item => item.ExamSessionId == sessionId).ToListAsync(cancellationToken);
        db.RoomSessions.RemoveRange(roomSessions);
        db.ExamSessions.Remove(session);
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.SessionChanged, nameof(ExamSession), session.Id,
            "Removed an exam session.", new { session.CourseCode, session.CourseTitle, session.Date, session.StartTime, session.EndTime }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    public async Task<ServiceResult<ScheduleOverview>> AddRoomAsync(
        RoomInput input,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }

        var name = input.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 50 || input.Location?.Trim().Length > 80)
        {
            return Fail("InvalidRoom", "Enter a room name up to 50 characters and location up to 80 characters.");
        }

        if (await db.Rooms.AnyAsync(item => item.Name == name, cancellationToken))
        {
            return Fail("DuplicateRoom", "A room with that name already exists.");
        }

        db.Rooms.Add(new Room
        {
            Name = name,
            Location = NormalizeOptional(input.Location),
            IsActive = true
        });
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    public async Task<ServiceResult<ScheduleOverview>> UpdateRoomAsync(
        int roomId,
        RoomInput input,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }

        var validation = ValidateRoom(input);
        if (validation is not null)
        {
            return validation;
        }

        var room = await db.Rooms.SingleOrDefaultAsync(item => item.Id == roomId, cancellationToken);
        if (room is null)
        {
            return Fail("RoomNotFound", "The room was not found.");
        }

        if (room.BuildingId.HasValue)
        {
            return Fail("ManagedCampusRoom", "Edit this room through Campus infrastructure.");
        }
        var name = input.Name.Trim();
        if (await db.Rooms.AnyAsync(item => item.Id != roomId && item.Name == name, cancellationToken))
        {
            return Fail("DuplicateRoom", "A room with that name already exists.");
        }

        room.Name = name;
        room.Location = NormalizeOptional(input.Location);
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    public async Task<ServiceResult<ScheduleOverview>> RemoveRoomAsync(
        int roomId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }

        var room = await db.Rooms.SingleOrDefaultAsync(item => item.Id == roomId, cancellationToken);
        if (room is null)
        {
            return Fail("RoomNotFound", "The room was not found.");
        }

        if (room.BuildingId.HasValue || await db.RoomReservations.AnyAsync(item => item.RoomId == roomId, cancellationToken))
        {
            return Fail("ManagedCampusRoom", "Campus rooms and reserved rooms are managed through Campus infrastructure.");
        }

        if (await db.RoomSessions.AnyAsync(item => item.RoomId == roomId && item.DutyAssignments.Any(), cancellationToken))
        {
            return Fail("RoomHasAssignments", "Remove its roster assignments before deleting this room.");
        }

        var roomSessions = await db.RoomSessions.Where(item => item.RoomId == roomId).ToListAsync(cancellationToken);
        db.RoomSessions.RemoveRange(roomSessions);
        db.Rooms.Remove(room);
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    public async Task<ServiceResult<ScheduleOverview>> AddRoomSessionAsync(
        RoomSessionInput input,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }

        if (input.RequiredInvigilators is < 1 or > 10)
        {
            return Fail("InvalidInvigilatorCount", "Each room session requires between 1 and 10 invigilators.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        if (await IsPublishedAsync(cancellationToken))
        {
            return Fail("PeriodNotEditable", "Start a roster revision before changing a published schedule.");
        }
        var period = await db.ExamPeriods.SingleOrDefaultAsync(item => item.IsActive, cancellationToken);
        var session = period is null ? null : await db.ExamSessions.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == input.ExamSessionId && item.ExamPeriodId == period.Id,
            cancellationToken);
        if (session is null)
        {
            return Fail("SessionNotFound", "Choose an exam session from the active period.");
        }

        var room = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(item => item.Id == input.RoomId && item.IsActive, cancellationToken);
        if (room is null)
        {
            return Fail("RoomNotFound", "Choose an active room.");
        }
        if (await CampusService.ReservedAsync(db, room.Id, session.Date, session.StartTime, session.EndTime, cancellationToken))
        {
            return Fail("RoomReserved", "This room is reserved or unavailable at that time.");
        }
        if (session.Students.HasValue && !room.ExamCapacity.HasValue)
        {
            return Fail("UnknownCapacity", "This examination requires a room with a configured examination capacity.");
        }
        if (session.RequiredRoomType is not null && !string.Equals(session.RequiredRoomType, room.RoomType, StringComparison.OrdinalIgnoreCase))
        {
            return Fail("RoomType", "This room does not meet the examination's room-type requirement.");
        }
        if (!room.IsShared && (room.DepartmentId is not int owner
            || !await db.ExaminationOfferings.AnyAsync(item => item.ExamSessionId == session.Id, cancellationToken)
            || await db.ExaminationOfferings.AnyAsync(item => item.ExamSessionId == session.Id && item.CourseOffering.Course.DepartmentId != owner, cancellationToken)))
        {
            return Fail("RoomOwnership", "This room is restricted to its owning department.");
        }

        if (await db.RoomSessions.AnyAsync(
            item => item.ExamSessionId == input.ExamSessionId && item.RoomId == input.RoomId,
            cancellationToken))
        {
            return Fail("DuplicateRoomSession", "That room is already listed for this exam session.");
        }

        if (await db.RoomSessions.AnyAsync(item => item.RoomId == input.RoomId
                && item.ExamSession.Date == session.Date && item.ExamSession.StartTime < session.EndTime
                && session.StartTime < item.ExamSession.EndTime, cancellationToken))
        {
            return Fail("RoomOverlap", "That room already has an exam during this time.");
        }

        if (session.Students is int students)
        {
            var capacities = await db.RoomSessions.Where(x => x.ExamSessionId == session.Id)
                .Select(x => x.Room.ExamCapacity).ToArrayAsync(cancellationToken);
            var sections = await db.ExaminationOfferings.Where(x => x.ExamSessionId == session.Id)
                .Select(x => x.CourseOffering.Section.Students).ToArrayAsync(cancellationToken);
            var size = AcademicDutyRules.EqualSectionSize(students, sections, capacities);
            var remaining = size.HasValue
                ? Math.Min(size.Value, students - capacities.Length * size.Value)
                : students - (capacities.Sum() ?? 0);
            if (remaining <= 0 || room.ExamCapacity < remaining)
            {
                return Fail("InsufficientSeats", "Choose a room covering the remaining students or use automatic allocation to split seating.");
            }
            if (input.RequiredInvigilators != CampusRoomRules.Invigilators(remaining))
            {
                return Fail("StaffingMismatch", "Use one invigilator per 30 seated students, rounding up.");
            }
        }
        var newSlot = new RoomSession
        {
            ExamSessionId = input.ExamSessionId,
            RoomId = input.RoomId,
            RequiredInvigilators = input.RequiredInvigilators
        };
        db.RoomSessions.Add(newSlot);
        await db.SaveChangesAsync(cancellationToken);
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.SessionChanged, nameof(RoomSession), newSlot.Id,
            "Added a room staffing requirement.", after: input));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    public async Task<ServiceResult<ScheduleOverview>> ChangeRoomRequirementAsync(int id, int? required, CancellationToken cancellationToken)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden();
        }
        if (required is < 1 or > 10)
        {
            return Fail("InvalidInvigilatorCount", "Each room session requires between 1 and 10 invigilators.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        if (await IsPublishedAsync(cancellationToken))
        {
            return Fail("PeriodNotEditable", "Start a roster revision before changing a published schedule.");
        }
        var slot = await db.RoomSessions.SingleOrDefaultAsync(item => item.Id == id && item.ExamSession.ExamPeriod.IsActive, cancellationToken);
        if (slot is null)
        {
            return Fail("RoomSessionNotFound", "That room requirement was not found.");
        }

        var assigned = await db.DutyAssignments.CountAsync(item => item.RoomSessionId == id, cancellationToken);
        if (assigned > (required ?? 0))
        {
            return Fail("RoomHasAssignments", "The new requirement cannot be lower than the number of assigned duties.");
        }

        if (required.HasValue && required != slot.RequiredInvigilators &&
            await db.ExaminationOfferings.AnyAsync(x => x.ExamSessionId == slot.ExamSessionId && x.ExamSession.Students != null, cancellationToken))
        {
            return Fail("StaffingMismatch", "Academic rooms use one invigilator per 30 seated students. Adjust seating before changing staffing.");
        }
        var previous = slot.RequiredInvigilators;
        if (required.HasValue)
        {
            slot.RequiredInvigilators = required.Value;
        }
        else
        {
            db.RoomSessions.Remove(slot);
        }

        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.SessionChanged, nameof(RoomSession), id,
            required.HasValue ? "Changed a room staffing requirement." : "Removed a room from an exam.",
            new { Required = previous }, new { Required = required }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<ScheduleOverview>.Success(await LoadOverviewAsync(cancellationToken));
    }

    private Task<bool> IsPublishedAsync(CancellationToken ct) =>
        db.Rosters.AnyAsync(x => x.ExamPeriod.IsActive && x.Status == RosterStatus.Published, ct);

    private async Task<ScheduleOverview> LoadOverviewAsync(CancellationToken cancellationToken)
    {
        var period = await db.ExamPeriods.AsNoTracking()
            .Where(item => item.IsActive)
            .Select(item => new { item.Id, item.Name, item.StartDate, item.EndDate })
            .SingleOrDefaultAsync(cancellationToken);
        if (period is null)
        {
            return new ScheduleOverview(null, null, null, null, [], [], []);
        }

        var sessions = await db.ExamSessions.AsNoTracking()
            .Where(item => item.ExamPeriodId == period.Id)
            .OrderBy(item => item.Date).ThenBy(item => item.StartTime)
            .Select(item => new ScheduleSessionRow(item.Id, item.CourseCode, item.CourseTitle, item.Date, item.StartTime, item.EndTime))
            .ToListAsync(cancellationToken);
        var rooms = await db.Rooms.AsNoTracking().Where(item => item.IsActive)
            .OrderBy(item => item.Name)
            .Select(item => new ScheduleRoomRow(item.Id, item.Name, item.Location))
            .ToListAsync(cancellationToken);
        var roomSessions = await db.RoomSessions.AsNoTracking()
            .Where(item => item.ExamSession.ExamPeriodId == period.Id)
            .OrderBy(item => item.ExamSession.Date).ThenBy(item => item.ExamSession.StartTime)
            .Select(item => new ScheduleRoomSessionRow(
                item.Id,
                item.ExamSessionId,
                item.ExamSession.CourseCode,
                item.ExamSession.Date,
                item.ExamSession.StartTime,
                item.RoomId,
                item.Room.Name,
                item.RequiredInvigilators))
            .ToListAsync(cancellationToken);

        return new ScheduleOverview(period.Id, period.Name, period.StartDate, period.EndDate, sessions, rooms, roomSessions);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private ServiceResult<ScheduleOverview>? ValidateSession(ExamSessionInput input)
    {
        var courseCode = input.CourseCode.Trim();
        var courseTitle = input.CourseTitle.Trim();
        if (string.IsNullOrWhiteSpace(courseCode) || courseCode.Length > 20 ||
            string.IsNullOrWhiteSpace(courseTitle) || courseTitle.Length > 120)
        {
            return Fail("InvalidCourse", "Enter a course code up to 20 characters and title up to 120 characters.");
        }

        if (input.EndTime <= input.StartTime)
        {
            return Fail("InvalidSessionTime", "Exam end time must be later than start time.");
        }

        return null;
    }

    private ServiceResult<ScheduleOverview>? ValidateRoom(RoomInput input)
    {
        var name = input.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 50 || input.Location?.Trim().Length > 80)
        {
            return Fail("InvalidRoom", "Enter a room name up to 50 characters and location up to 80 characters.");
        }

        return null;
    }

    private static ServiceResult<ScheduleOverview> Fail(string code, string message) =>
        ServiceResult<ScheduleOverview>.Failure(code, message);

    private static ServiceResult<ScheduleOverview> Forbidden() =>
        Fail("Forbidden", "Coordinator access is required to edit the schedule.");
}
