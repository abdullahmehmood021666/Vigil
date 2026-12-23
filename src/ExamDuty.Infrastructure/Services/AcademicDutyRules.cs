using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

internal static class AcademicDutyRules
{
    // A grouped exam can have more physical capacity than its seated sections.
    // Use their equal headcount without inferring which section uses which room.
    internal static int? EqualSectionSize(int students, int?[] counts, int?[] capacities)
    {
        if (counts.Length < 2 || counts[0] is not int size || size <= 0 || counts.Any(x => x != size) ||
            students != size * counts.Length || capacities.Any(x => x is null || x < size))
        {
            return null;
        }
        return size;
    }

    internal static async Task<ILookup<int, TimeWindow>> TeachingWindowsAsync(AppDbContext db, CancellationToken ct)
    {
        var rows = await db.ExaminationOfferings.AsNoTracking()
            .Where(item => item.ExamSession.ExamPeriod.IsActive && item.ExamSession.ExamPeriod.ReserveInstructors)
            .Select(item => new { item.CourseOffering.InstructorId, item.ExamSession.Date, item.ExamSession.StartTime, item.ExamSession.EndTime })
            .Distinct().ToListAsync(ct);
        return rows.ToLookup(row => row.InstructorId, row => new TimeWindow(row.Date, row.StartTime, row.EndTime));
    }

    internal static StaffProfile Profile(Staff staff, ILookup<int, TimeWindow> teaching) =>
        new(staff.Id, staff.FullName, staff.MaxTotalDuties, staff.MaxDutiesPerDay, staff.IsActive && staff.InvigilationEligible,
            staff.UnavailablePeriods.Select(item => new TimeWindow(item.Date, item.StartTime, item.EndTime))
                .Concat(teaching[staff.Id]).ToArray());

    internal static async Task<bool> HasUnseatedExaminationsAsync(AppDbContext db, CancellationToken ct) =>
        await db.ExamSessions.AnyAsync(item => item.ExamPeriod.IsActive && item.Offerings.Any()
            && (item.Students == null || (item.RoomSessions.Sum(slot => slot.Room.ExamCapacity) ?? 0) < item.Students), ct);

    // Query the proposed state after SaveChanges, while the campus transaction can still roll back.
    internal static async Task<bool> DraftStillValidAsync(AppDbContext db, CancellationToken ct)
    {
        var duties = await db.DutyAssignments.AsNoTracking().Where(x => x.Roster.ExamPeriod.IsActive)
            .Include(x => x.RoomSession).ThenInclude(x => x.ExamSession)
            .Include(x => x.Staff).ThenInclude(x => x.UnavailablePeriods).AsSplitQuery().ToListAsync(ct);
        if (duties.Count == 0 || IsValidDraft(duties, await TeachingWindowsAsync(db, ct)))
        {
            return true;
        }
        db.ChangeTracker.Clear();
        return false;
    }

    internal static bool IsValidDraft(IEnumerable<DutyAssignment> assignments, ILookup<int, TimeWindow> teaching)
    {
        var validator = new RuleValidator();
        foreach (var group in assignments.GroupBy(item => item.StaffId))
        {
            var staff = group.First().Staff;
            var profile = Profile(staff, teaching);
            var duties = group.Select(item =>
            {
                var session = item.RoomSession.ExamSession;
                return new AssignedDuty(staff.Id, item.RoomSessionId, session.Id, new TimeWindow(session.Date, session.StartTime, session.EndTime));
            }).ToArray();
            foreach (var duty in duties)
            {
                var target = new DutySlot(duty.RoomSessionId, duty.SessionId, duty.Window, 1);
                if (!validator.Validate(profile, target, duties.Where(item => item != duty).ToArray()).IsValid)
                {
                    return false;
                }
            }
        }
        return true;
    }
}
