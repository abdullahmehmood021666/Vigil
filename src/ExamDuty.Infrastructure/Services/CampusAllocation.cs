using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

public sealed class CampusAllocation(AppDbContext db, ICurrentUser actor)
{
    public Task<ServiceResult<int>> AssignAsync(int periodId, CancellationToken ct) =>
        ApplyAsync(periodId, null, null, ct);

    public Task<ServiceResult<int>> ChangeAsync(int periodId, string? operation, int? confirmedCount, CancellationToken ct) =>
        operation is "reset" or "reallocate" && confirmedCount is >= 0
            ? ApplyAsync(periodId, operation, confirmedCount, ct)
            : Task.FromResult(Fail("ConfirmationRequired", "Review the scope and confirm the room allocation change."));

    private async Task<ServiceResult<int>> ApplyAsync(int periodId, string? operation, int? confirmedCount, CancellationToken ct)
    {
        if (!actor.CanManageExams)
        {
            return Fail("Forbidden", "Exam operations access is required.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CampusService.LockAsync(db, ct);
        var period = await db.ExamPeriods.Include(item => item.Roster).SingleOrDefaultAsync(item => item.Id == periodId && item.IsActive, ct);
        if (period is null || period.Roster?.Status == RosterStatus.Published)
        {
            return Fail("PeriodNotEditable", "Activate an editable examination period first.");
        }

        var removed = 0;
        if (operation is not null)
        {
            var existingSlots = db.RoomSessions.Where(item => item.ExamSession.ExamPeriodId == periodId);
            if (await existingSlots.CountAsync(ct) != confirmedCount)
            {
                return Fail("AllocationChanged", "Room allocations have changed. Reload the seating plan before confirming.");
            }
            if (await existingSlots.AnyAsync(x => x.DutyAssignments.Any(), ct))
            {
                return Fail("DraftDutiesExist", "Reset draft duties before removing the rooms they reference.");
            }
            if (operation == "reallocate" && await existingSlots.AnyAsync(x => !x.ExamSession.Offerings.Any(), ct))
            {
                return Fail("UnlinkedExams", "The seating plan contains unlinked exams. Keep their manual seating or reset explicitly.");
            }
            removed = await existingSlots.ExecuteDeleteAsync(ct);
            if (operation == "reset")
            {
                db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.CampusChanged, nameof(ExamPeriod), periodId,
                    $"Reset {removed} room assignments for the active period."));
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return ServiceResult<int>.Success(removed);
            }
        }

        var examinations = await db.ExamSessions.Where(item => item.ExamPeriodId == periodId && item.Offerings.Any())
            .Include(item => item.Offerings).ThenInclude(item => item.CourseOffering).ThenInclude(item => item.Course)
            .Include(item => item.Offerings).ThenInclude(item => item.CourseOffering).ThenInclude(item => item.Section)
            .OrderBy(item => item.Date).ThenBy(item => item.StartTime).ThenByDescending(item => item.Students).ThenBy(item => item.Id)
            .ToListAsync(ct);
        if (examinations.Count == 0)
        {
            return Fail("NoAcademicExams", "Import a timetable before allocating campus rooms.");
        }
        var rooms = await db.Rooms.AsNoTracking().Where(item => item.IsActive && item.ExamCapacity != null)
            .OrderBy(item => item.Name).ToListAsync(ct);
        var reserved = (await db.RoomReservations.AsNoTracking().Where(item => item.Date >= period.StartDate && item.Date <= period.EndDate)
            .ToListAsync(ct)).ToLookup(item => item.RoomId, item => new TimeWindow(item.Date, item.StartTime, item.EndTime));
        var occupied = await db.RoomSessions.AsNoTracking().Include(item => item.Room).Include(item => item.ExamSession)
            .Where(item => item.ExamSession.Date >= period.StartDate && item.ExamSession.Date <= period.EndDate).ToListAsync(ct);
        var additions = new List<RoomSession>();
        foreach (var exam in examinations)
        {
            if (exam.Students is not > 0)
            {
                return Fail("StudentCountMissing", $"Enter the student count for {exam.CourseTitle} before allocating rooms.");
            }
            var window = Window(exam);
            var existing = occupied.Where(item => item.ExamSessionId == exam.Id).ToArray();
            var sectionSize = AcademicDutyRules.EqualSectionSize(exam.Students.Value,
                exam.Offerings.Select(x => x.CourseOffering.Section.Students).ToArray(),
                existing.Select(x => x.Room.ExamCapacity).ToArray());
            var remaining = exam.Students.Value - existing.Sum(item => sectionSize ?? item.Room.ExamCapacity ?? 0);
            var departments = exam.Offerings.Select(item => item.CourseOffering.Course.DepartmentId).Distinct().ToArray();
            var options = rooms.Where(room => (room.IsShared || (departments.Length == 1 && room.DepartmentId == departments[0]))
                && (exam.RequiredRoomType is null || string.Equals(exam.RequiredRoomType, room.RoomType, StringComparison.OrdinalIgnoreCase))
                && !reserved[room.Id].Any(window.OverlapsWith)
                && !occupied.Concat(additions).Any(item => item.RoomId == room.Id && window.OverlapsWith(Window(item.ExamSession)))).ToList();
            while (remaining > 0 && options.Count > 0)
            {
                var needed = Math.Min(remaining, sectionSize ?? remaining);
                var room = options.OrderBy(item => item.ExamCapacity < needed)
                    .ThenBy(item => item.ExamCapacity >= needed ? item.ExamCapacity : -item.ExamCapacity).ThenBy(item => item.Id).First();
                var seats = Math.Min(needed, room.ExamCapacity!.Value);
                additions.Add(new RoomSession
                {
                    ExamSession = exam,
                    RoomId = room.Id,
                    RequiredInvigilators = CampusRoomRules.Invigilators(seats)
                });
                remaining -= seats;
                options.Remove(room);
            }
            if (remaining > 0)
            {
                return Fail("RoomShortage", $"{exam.CourseTitle} on {exam.Date:dd MMM yyyy} still needs {remaining} seats. Check room capacities, reservations, and restrictions. No room assignments were saved.");
            }
        }
        if (additions.Count == 0 && operation is null)
        {
            return ServiceResult<int>.Success(0);
        }
        db.RoomSessions.AddRange(additions);
        db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.CampusChanged, nameof(ExamPeriod), periodId,
            $"Allocated {additions.Count} examination rooms.", after: new { Count = additions.Count, Removed = removed }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(additions.Count);
    }

    private static TimeWindow Window(ExamSession exam) => new(exam.Date, exam.StartTime, exam.EndTime);
    private static ServiceResult<int> Fail(string code, string message) => ServiceResult<int>.Failure(code, message);
}
