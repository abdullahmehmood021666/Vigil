using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Allocation;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

/// <summary>Loads active-period data, runs the framework-free allocator, and saves its draft.</summary>
public sealed class RosterAllocationService(AppDbContext db, ICurrentUser currentUser) : IRosterAllocationService
{
    private readonly Allocator _allocator = new(new RuleValidator());

    public async Task<ServiceResult<int>> ResetAsync(int rosterId, int version, int assignmentCount, CancellationToken ct)
    {
        if (!currentUser.CanManageExams)
        {
            return ServiceResult<int>.Failure("Forbidden", "Exam operations access is required.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CampusService.LockAsync(db, ct);
        var roster = await db.Rosters.AsNoTracking().SingleOrDefaultAsync(x => x.Id == rosterId && x.ExamPeriod.IsActive, ct);
        if (roster is null || roster.Status == RosterStatus.Published)
        {
            return ServiceResult<int>.Failure("PeriodNotEditable", "Start a revision before resetting a published roster.");
        }

        var duties = db.DutyAssignments.Where(x => x.RosterId == rosterId);
        if (roster.CurrentVersion != version || await duties.CountAsync(ct) != assignmentCount)
        {
            return ServiceResult<int>.Failure("DraftChanged", "The draft changed. Reload before confirming the reset.");
        }

        var removed = await duties.ExecuteDeleteAsync(ct);
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.AllocationGenerated, nameof(Roster), rosterId,
            $"Reset {removed} draft duties.", before: new { Count = removed, Version = version }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(removed);
    }

    public async Task<ServiceResult<AllocationResult>> GenerateAsync(
        bool keepExisting,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.CanManageExams)
        {
            return ServiceResult<AllocationResult>.Failure("Forbidden", "Coordinator access is required to generate a roster.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var period = await db.ExamPeriods
            .SingleOrDefaultAsync(item => item.IsActive, cancellationToken);
        if (period is null)
        {
            return ServiceResult<AllocationResult>.Failure("NoActivePeriod", "Create an active exam period before generating a roster.");
        }
        if (await AcademicDutyRules.HasUnseatedExaminationsAsync(db, cancellationToken))
        {
            return ServiceResult<AllocationResult>.Failure("UnseatedExaminations", "Confirm student counts and allocate enough examination rooms before generating duties.");
        }

        var sessions = await db.ExamSessions
            .AsNoTracking()
            .Where(item => item.ExamPeriodId == period.Id)
            .OrderBy(item => item.Date)
            .ThenBy(item => item.StartTime)
            .ThenBy(item => item.Id)
            .Select(item => new { item.Id, item.Date, item.StartTime, item.EndTime })
            .ToListAsync(cancellationToken);
        var sessionTimes = sessions.ToDictionary(item => item.Id);

        var roomSessions = await db.RoomSessions
            .AsNoTracking()
            .Where(item => item.ExamSession.ExamPeriodId == period.Id)
            .OrderBy(item => item.ExamSession.Date)
            .ThenBy(item => item.ExamSession.StartTime)
            .ThenBy(item => item.Id)
            .Select(item => new { item.Id, item.ExamSessionId, item.RequiredInvigilators })
            .ToListAsync(cancellationToken);
        var slots = roomSessions.Select(item =>
        {
            var session = sessionTimes[item.ExamSessionId];
            return new DutySlot(
                item.Id,
                item.ExamSessionId,
                new TimeWindow(session.Date, session.StartTime, session.EndTime),
                item.RequiredInvigilators);
        }).ToArray();

        var staffRows = await db.Staff
            .AsNoTracking()
            .Where(item => item.IsActive)
            .OrderBy(item => item.Id)
            .Select(item => new { item.Id, item.FullName, item.MaxTotalDuties, item.MaxDutiesPerDay, Eligible = item.IsActive && item.InvigilationEligible })
            .ToListAsync(cancellationToken);
        var staffIds = staffRows.Select(item => item.Id).ToArray();
        var unavailableRows = await db.UnavailablePeriods
            .AsNoTracking()
            .Where(item => staffIds.Contains(item.StaffId) && item.Date >= period.StartDate && item.Date <= period.EndDate)
            .Select(item => new { item.StaffId, item.Date, item.StartTime, item.EndTime })
            .ToListAsync(cancellationToken);
        var unavailableByStaff = unavailableRows
            .GroupBy(item => item.StaffId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<TimeWindow>)group
                    .Select(item => new TimeWindow(item.Date, item.StartTime, item.EndTime))
                    .ToArray());
        var teaching = await AcademicDutyRules.TeachingWindowsAsync(db, cancellationToken);
        var profiles = staffRows.Select(item => new StaffProfile(
            item.Id,
            item.FullName,
            item.MaxTotalDuties,
            item.MaxDutiesPerDay,
            item.Eligible,
            unavailableByStaff.GetValueOrDefault(item.Id, []).Concat(teaching[item.Id]).ToArray())).ToArray();

        var roster = await db.Rosters
            .Include(item => item.DutyAssignments)
            .SingleOrDefaultAsync(item => item.ExamPeriodId == period.Id, cancellationToken);
        if (roster?.Status == RosterStatus.Published)
        {
            return ServiceResult<AllocationResult>.Failure(
                "PublishedRoster",
                "The roster is published. Start a revision before generating a replacement draft.");
        }

        if (keepExisting && !await AcademicDutyRules.DraftStillValidAsync(db, cancellationToken))
        {
            return ServiceResult<AllocationResult>.Failure("InvalidExistingAssignments", "Resolve invalid draft duties or regenerate the draft before filling vacancies.");
        }

        var existing = keepExisting
            ? roster?.DutyAssignments
            .Select(assignment =>
            {
                var session = sessionTimes[roomSessions.Single(item => item.Id == assignment.RoomSessionId).ExamSessionId];
                return new AssignedDuty(
                    assignment.StaffId,
                    assignment.RoomSessionId,
                    session.Id,
                    new TimeWindow(session.Date, session.StartTime, session.EndTime));
            })
            .ToArray() ?? []
            : [];
        AllocationResult allocation;
        try
        {
            allocation = _allocator.Generate(new AllocationRequest(profiles, slots, existing, keepExisting));
        }
        catch (ArgumentException)
        {
            return ServiceResult<AllocationResult>.Failure(
                "InvalidExistingAssignments",
                "Some current assignments refer to staff or room sessions outside this active exam period.");
        }

        roster ??= new Roster
        {
            ExamPeriodId = period.Id,
            Name = $"{period.Name} duty roster",
            Status = RosterStatus.Draft,
            CreatedAt = DateTime.UtcNow
        };
        var isNew = roster.Id == 0;
        var assignedPairs = allocation.Assignments.Select(item => (item.RoomSessionId, item.StaffId)).ToHashSet();
        var stored = roster.DutyAssignments.ToDictionary(item => (item.RoomSessionId, item.StaffId));
        if (isNew)
        {
            db.Rosters.Add(roster);
        }
        else
        {
            db.Entry(roster).Property(item => item.Status).IsModified = true;
            db.DutyAssignments.RemoveRange(stored.Where(item => !assignedPairs.Contains(item.Key)).Select(item => item.Value));
        }

        var now = DateTime.UtcNow;
        foreach (var assignment in allocation.Assignments)
        {
            if (stored.TryGetValue((assignment.RoomSessionId, assignment.StaffId), out var previous))
            {
                if (!keepExisting)
                {
                    previous.Source = AssignmentSource.Auto;
                    previous.AssignedAt = now;
                }
                continue;
            }

            db.DutyAssignments.Add(new DutyAssignment
            {
                Roster = roster,
                RoomSessionId = assignment.RoomSessionId,
                StaffId = assignment.StaffId,
                Source = AssignmentSource.Auto,
                AssignedAt = now
            });
        }

        try
        {
            if (isNew)
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.AllocationGenerated, nameof(Roster), roster.Id,
                "Generated the draft roster.", null, new { Assigned = allocation.Assignments.Count, Missing = allocation.Vacancies.Sum(item => item.Missing), keepExisting }));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<AllocationResult>.Failure("RosterChanged", "The roster changed. Reload and try again.");
        }

        return ServiceResult<AllocationResult>.Success(allocation);
    }
}
