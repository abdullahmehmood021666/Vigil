using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ExamDuty.Infrastructure.Services;

public sealed class PublishService(AppDbContext db, ICurrentUser currentUser, IRealtimeNotifier notifier, ILogger<PublishService> logger) : IPublishService
{
    public async Task<ServiceResult<VersionIndex>> ListAsync(CancellationToken cancellationToken, int? periodId = null)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<VersionIndex>();
        }

        var period = await db.ExamPeriods.AsNoTracking().Where(item => periodId.HasValue ? item.Id == periodId : item.IsActive)
            .Select(item => new { item.Id, item.Name, item.IsActive }).SingleOrDefaultAsync(cancellationToken);
        if (period is null)
        {
            return periodId.HasValue
                ? ServiceResult<VersionIndex>.Failure("PeriodNotFound", "That examination period could not be found.")
                : ServiceResult<VersionIndex>.Success(new(null, [], 0, 0, null, null, false));
        }
        var roster = await db.Rosters.AsNoTracking().Where(item => item.ExamPeriodId == period.Id)
            .Select(item => new { item.Id, item.ExamPeriodId, item.Status, Assigned = item.DutyAssignments.Count }).SingleOrDefaultAsync(cancellationToken);
        var versions = await PeriodVersions(period.Id)
            .OrderByDescending(item => item.VersionNumber).Take(100)
            .Select(item => new VersionSummary(item.VersionNumber, item.PublishedAt, item.PublishedByName,
                item.Note, item.DutyCount, item.VacancyCount)).ToListAsync(cancellationToken);
        var vacancies = 0;
        if (period.IsActive && roster is not null)
        {
            var coverage = await db.RoomSessions.AsNoTracking().Where(item => item.ExamSession.ExamPeriodId == roster.ExamPeriodId)
                .Select(item => new { item.RequiredInvigilators, Assigned = item.DutyAssignments.Count(duty => duty.RosterId == roster.Id) })
                .ToListAsync(cancellationToken);
            vacancies = coverage.Sum(item => Math.Max(0, item.RequiredInvigilators - item.Assigned));
        }
        return ServiceResult<VersionIndex>.Success(new(roster?.Status, versions, roster?.Assigned ?? 0, vacancies, period.Id, period.Name, period.IsActive));
    }

    public async Task<ServiceResult<VersionSheet>> GetAsync(int number, CancellationToken cancellationToken, int? periodId = null)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<VersionSheet>();
        }

        var version = await PeriodVersions(periodId).Where(item => item.VersionNumber == number)
            .SingleOrDefaultAsync(cancellationToken);
        if (version is null)
        {
            return ServiceResult<VersionSheet>.Failure("VersionNotFound", "That roster version was not found.");
        }

        var duties = await LoadDutiesAsync(version.Id, cancellationToken);
        return ServiceResult<VersionSheet>.Success(new(new VersionSummary(version.VersionNumber, version.PublishedAt,
            version.PublishedByName, version.Note, version.DutyCount, version.VacancyCount), duties));
    }

    public async Task<ServiceResult<VersionComparison>> CompareAsync(int from, int to, CancellationToken cancellationToken, int? periodId = null)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<VersionComparison>();
        }
        var selectedId = periodId ?? await db.ExamPeriods.AsNoTracking().Where(item => item.IsActive)
            .Select(item => (int?)item.Id).SingleOrDefaultAsync(cancellationToken);
        if (selectedId is null)
        {
            return ServiceResult<VersionComparison>.Failure("PeriodNotFound", "Select an examination period to compare its roster versions.");
        }
        var before = await GetAsync(from, cancellationToken, selectedId);
        var after = await GetAsync(to, cancellationToken, selectedId);
        if (!before.IsSuccess || !after.IsSuccess)
        {
            var error = before.Error ?? after.Error!;
            return ServiceResult<VersionComparison>.Failure(error.Code, error.Message);
        }

        return ServiceResult<VersionComparison>.Success(Compare(from, to, before.Value!.Duties, after.Value!.Duties));
    }

    private IQueryable<RosterVersion> PeriodVersions(int? periodId) => db.RosterVersions.AsNoTracking()
        .Where(item => periodId.HasValue ? item.Roster.ExamPeriodId == periodId : item.Roster.ExamPeriod.IsActive);

    public async Task<ServiceResult<int>> PublishAsync(string? note, bool confirmVacancies, CancellationToken cancellationToken, int? periodId = null)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<int>();
        }
        if (note?.Trim().Length > 200)
        {
            return ServiceResult<int>.Failure("InvalidNote", "The publication note can have up to 200 characters.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var roster = await db.Rosters.Include(item => item.DutyAssignments)
            .ThenInclude(item => item.RoomSession).ThenInclude(item => item.ExamSession)
            .Include(item => item.DutyAssignments).ThenInclude(item => item.RoomSession).ThenInclude(item => item.Room)
            .Include(item => item.DutyAssignments).ThenInclude(item => item.Staff).ThenInclude(item => item.UnavailablePeriods)
            .AsSplitQuery().SingleOrDefaultAsync(item => item.ExamPeriod.IsActive && (!periodId.HasValue || item.ExamPeriodId == periodId), cancellationToken);
        if (roster is null || roster.Status == RosterStatus.Published || roster.DutyAssignments.Count == 0)
        {
            return ServiceResult<int>.Failure("NoDraft", "Generate an editable draft with at least one duty before publishing.");
        }

        var assigned = roster.DutyAssignments.ToLookup(item => item.RoomSessionId);
        var slots = await db.RoomSessions.AsNoTracking().Where(item => item.ExamSession.ExamPeriodId == roster.ExamPeriodId)
            .Select(item => new { item.Id, item.RequiredInvigilators }).ToListAsync(cancellationToken);
        var vacancies = slots.Sum(slot => Math.Max(0, slot.RequiredInvigilators - assigned[slot.Id].Count()));
        if (vacancies > 0 && await db.TimetableImports.AnyAsync(x => x.ExamPeriodId == roster.ExamPeriodId &&
            x.Fingerprint == Persistence.Seeding.FallDataset.Digest, cancellationToken))
        {
            return ServiceResult<int>.Failure("IncompleteEvaluation", "Fill all vacant places before publishing this evaluation roster.");
        }
        if (vacancies > 0 && !confirmVacancies)
        {
            return ServiceResult<int>.Failure("ConfirmVacancies", $"There are {vacancies} vacant places. Confirm that you want to publish with vacancies.");
        }
        var teaching = await AcademicDutyRules.TeachingWindowsAsync(db, cancellationToken);
        if (slots.Any(slot => assigned[slot.Id].Count() > slot.RequiredInvigilators) || !AcademicDutyRules.IsValidDraft(roster.DutyAssignments, teaching)
            || await AcademicDutyRules.HasUnseatedExaminationsAsync(db, cancellationToken))
        {
            return ServiceResult<int>.Failure("InvalidDraft", "The draft no longer satisfies the schedule or staff rules. Review or regenerate it.");
        }

        var duties = roster.DutyAssignments.Select(ToSnapshot).ToArray();
        var now = DateTime.UtcNow;
        var number = roster.CurrentVersion + 1;
        var version = new RosterVersion
        {
            RosterId = roster.Id,
            VersionNumber = number,
            PublishedAt = now,
            PublishedByUserId = currentUser.Id,
            PublishedByName = currentUser.Name[..Math.Min(currentUser.Name.Length, 100)],
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            DutyCount = duties.Length,
            VacancyCount = vacancies
        };
        foreach (var duty in duties)
        {
            version.Duties.Add(new PublishedDuty
            {
                StaffId = duty.StaffId,
                StaffName = duty.StaffName,
                EmployeeNumber = duty.EmployeeNumber,
                CourseCode = duty.CourseCode,
                CourseTitle = duty.CourseTitle,
                RoomName = duty.Room,
                Date = duty.Date,
                StartTime = duty.Starts,
                EndTime = duty.Ends,
                Hours = duty.Hours
            });
        }

        var notificationCount = await AddNotificationsAsync(roster, version, duties, now, cancellationToken);
        db.RosterVersions.Add(version);
        roster.CurrentVersion = number;
        roster.Status = RosterStatus.Published;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.RosterPublished, nameof(Roster), roster.Id,
            $"Published version {number} with {duties.Length} duties and {vacancies} vacant places.", null, new { number, vacancies }));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed();
        }

        await transaction.CommitAsync(cancellationToken);
        foreach (var notice in notificationCount)
        {
            try
            {
                await notifier.NotifyAsync(notice.StaffId, notice.Message, CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Live notice for staff {StaffId} failed; the stored notice is available", notice.StaffId);
            }
        }
        return ServiceResult<int>.Success(number);
    }

    public async Task<ServiceResult<int>> StartRevisionAsync(CancellationToken cancellationToken, int? periodId = null)
    {
        if (!currentUser.CanManageExams)
        {
            return Forbidden<int>();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var roster = await db.Rosters.SingleOrDefaultAsync(
            item => item.ExamPeriod.IsActive && (!periodId.HasValue || item.ExamPeriodId == periodId), cancellationToken);
        if (roster?.Status != RosterStatus.Published)
        {
            return ServiceResult<int>.Failure("NoPublication", "Publish a roster before starting a revision.");
        }

        roster.Status = RosterStatus.Revising;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, AuditAction.RosterRevisionStarted, nameof(Roster), roster.Id,
            $"Started revision of version {roster.CurrentVersion}."));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed();
        }
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<int>.Success(roster.CurrentVersion);
    }

    private async Task<List<SnapshotDuty>> LoadDutiesAsync(int versionId, CancellationToken cancellationToken) =>
        await db.PublishedDuties.AsNoTracking().Where(item => item.RosterVersionId == versionId)
            .OrderBy(item => item.Date).ThenBy(item => item.StartTime).ThenBy(item => item.RoomName).ThenBy(item => item.StaffId)
            .Select(item => new SnapshotDuty(item.StaffId, item.StaffName, item.EmployeeNumber, item.CourseCode,
                item.CourseTitle, item.RoomName, item.Date, item.StartTime, item.EndTime, item.Hours)).ToListAsync(cancellationToken);

    private async Task<List<Notification>> AddNotificationsAsync(Roster roster, RosterVersion version,
        SnapshotDuty[] duties, DateTime now, CancellationToken cancellationToken)
    {
        if (roster.CurrentVersion == 0)
        {
            return [];
        }

        var previousId = await db.RosterVersions.Where(item => item.RosterId == roster.Id && item.VersionNumber == roster.CurrentVersion)
            .Select(item => item.Id).SingleAsync(cancellationToken);
        var previous = await LoadDutiesAsync(previousId, cancellationToken);
        var delta = Compare(roster.CurrentVersion, version.VersionNumber, previous, duties);
        var notices = delta.Added.Concat(delta.Removed).GroupBy(item => item.StaffId).Select(group => new Notification
        {
            StaffId = group.Key,
            RosterVersion = version,
            CreatedAt = now,
            Message = $"Your invigilation duties were revised in version {version.VersionNumber} ({group.Count()} changes). Open My Duties to review."
        }).ToList();
        db.Notifications.AddRange(notices);
        return notices;
    }

    private static VersionComparison Compare(int from, int to, IReadOnlyList<SnapshotDuty> before, IReadOnlyList<SnapshotDuty> after)
    {
        var beforeKeys = before.Select(Key).ToHashSet();
        var afterKeys = after.Select(Key).ToHashSet();
        return new VersionComparison(from, to, after.Where(item => !beforeKeys.Contains(Key(item))).ToArray(),
            before.Where(item => !afterKeys.Contains(Key(item))).ToArray(), after.Where(item => beforeKeys.Contains(Key(item))).ToArray());
    }

    private static (int, string, DateOnly, TimeOnly, TimeOnly, string) Key(SnapshotDuty item) =>
        (item.StaffId, item.CourseCode, item.Date, item.Starts, item.Ends, item.Room);

    private static SnapshotDuty ToSnapshot(DutyAssignment item)
    {
        var session = item.RoomSession.ExamSession;
        return new SnapshotDuty(item.StaffId, item.Staff.FullName, item.Staff.EmployeeNumber, session.CourseCode,
            session.CourseTitle, item.RoomSession.Room.Name, session.Date, session.StartTime, session.EndTime, session.Hours);
    }

    private static ServiceResult<T> Forbidden<T>() => ServiceResult<T>.Failure("Forbidden", "Coordinator access is required.");
    private static ServiceResult<int> Changed() => ServiceResult<int>.Failure("RosterChanged", "The roster changed. Reload and try again.");
}
