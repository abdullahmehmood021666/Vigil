using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

public sealed class ReplacementService(AppDbContext db, ICurrentUser currentUser) : IReplacementService
{
    private readonly RuleValidator _validator = new();

    public async Task<ServiceResult<ReplacementOptions>> GetCandidatesAsync(int assignmentId, CancellationToken cancellationToken)
    {
        var context = await LoadAsync(assignmentId, cancellationToken);
        if (context.Value is not { } duty)
        {
            return ServiceResult<ReplacementOptions>.Failure(context.Error!.Code, context.Error.Message);
        }

        var staff = await db.Staff.AsNoTracking().Include(person => person.UnavailablePeriods)
            .Where(person => person.Id != duty.StaffId).ToListAsync(cancellationToken);
        var assignments = await LoadDutiesAsync(duty.RosterId, cancellationToken);
        var teaching = await AcademicDutyRules.TeachingWindowsAsync(db, cancellationToken);
        var candidates = staff.Select(person => Candidate(duty, person, assignments[person.Id], teaching))
            .OrderBy(person => person.Violations.Count > 0).ThenBy(person => person.Hours).ThenBy(person => person.StaffId).ToArray();
        return ServiceResult<ReplacementOptions>.Success(new(
            duty.Id, duty.RoomSession.ExamSession.CourseCode, duty.RoomSession.Room.Name, duty.Staff.FullName, candidates, duty.RoomSession.ExamSession.CourseTitle,
            duty.RoomSession.ExamSession.Date, duty.RoomSession.ExamSession.StartTime, duty.RoomSession.ExamSession.EndTime));
    }

    public async Task<ServiceResult<string>> ReplaceAsync(int assignmentId, int staffId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var context = await LoadAsync(assignmentId, cancellationToken);
        if (context.Value is not { } duty)
        {
            return ServiceResult<string>.Failure(context.Error!.Code, context.Error.Message);
        }

        var staff = await db.Staff.AsNoTracking().Include(person => person.UnavailablePeriods)
            .SingleOrDefaultAsync(person => person.Id == staffId, cancellationToken);
        if (staff is null || staffId == duty.StaffId)
        {
            return ServiceResult<string>.Failure("InvalidCandidate", "Select a different staff member.");
        }

        var assignments = await LoadDutiesAsync(duty.RosterId, cancellationToken);
        var teaching = await AcademicDutyRules.TeachingWindowsAsync(db, cancellationToken);
        var candidate = Candidate(duty, staff, assignments[staffId], teaching);
        if (candidate.Violations.Count > 0)
        {
            return ServiceResult<string>.Failure("RuleViolation", string.Join(" ", candidate.Violations.Select(item => item.Message)));
        }

        var previousStaff = duty.StaffId;
        duty.StaffId = staffId;
        duty.Source = AssignmentSource.Manual;
        duty.AssignedAt = DateTime.UtcNow;
        db.Entry(duty.Roster).Property(item => item.Status).IsModified = true;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.DutyReplaced, nameof(DutyAssignment), duty.Id,
            "Replaced an invigilator in the draft.", new { StaffId = previousStaff }, new { StaffId = staffId }));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<string>.Failure("RosterChanged", "The roster changed. Reload the roster and try again.");
        }

        return ServiceResult<string>.Success($"Replaced duty with {staff.FullName}.");
    }

    private async Task<ServiceResult<DutyAssignment>> LoadAsync(int id, CancellationToken cancellationToken)
    {
        if (!currentUser.CanManageExams)
        {
            return ServiceResult<DutyAssignment>.Failure("Forbidden", "Coordinator access is required.");
        }

        var duty = await db.DutyAssignments.Include(item => item.Roster).Include(item => item.Staff)
            .Include(item => item.RoomSession).ThenInclude(item => item.Room)
            .Include(item => item.RoomSession).ThenInclude(item => item.ExamSession)
            .SingleOrDefaultAsync(item => item.Id == id && item.Roster.ExamPeriod.IsActive, cancellationToken);
        if (duty is null)
        {
            return ServiceResult<DutyAssignment>.Failure("NotFound", "The assignment could not be found.");
        }

        return duty.Roster.Status == RosterStatus.Published
            ? ServiceResult<DutyAssignment>.Failure("PublishedRoster", "Start a revision before replacing a duty.")
            : ServiceResult<DutyAssignment>.Success(duty);
    }

    private async Task<ILookup<int, AssignedDuty>> LoadDutiesAsync(int rosterId, CancellationToken cancellationToken)
    {
        var duties = await db.DutyAssignments.AsNoTracking().Where(item => item.RosterId == rosterId)
            .Select(item => new
            {
                item.StaffId,
                item.RoomSessionId,
                item.RoomSession.ExamSessionId,
                item.RoomSession.ExamSession.Date,
                item.RoomSession.ExamSession.StartTime,
                item.RoomSession.ExamSession.EndTime
            })
            .ToListAsync(cancellationToken);
        return duties.ToLookup(item => item.StaffId, item => new AssignedDuty(item.StaffId, item.RoomSessionId, item.ExamSessionId,
            new TimeWindow(item.Date, item.StartTime, item.EndTime)));
    }

    private ReplacementCandidate Candidate(DutyAssignment assignment, Staff staff, IEnumerable<AssignedDuty> currentDuties, ILookup<int, TimeWindow> teaching)
    {
        var session = assignment.RoomSession.ExamSession;
        var slot = new DutySlot(assignment.RoomSessionId, session.Id, new TimeWindow(session.Date, session.StartTime, session.EndTime),
            assignment.RoomSession.RequiredInvigilators);
        var profile = AcademicDutyRules.Profile(staff, teaching);
        var duties = currentDuties.ToArray();
        return new ReplacementCandidate(staff.Id, staff.FullName,
            duties.Sum(item => (decimal)(item.Window.End - item.Window.Start).TotalHours), _validator.Validate(profile, slot, duties).Violations,
            staff.EmployeeNumber, staff.DepartmentId);
    }
}
