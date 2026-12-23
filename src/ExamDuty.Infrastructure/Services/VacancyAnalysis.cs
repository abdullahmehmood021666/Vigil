using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Rules;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

public sealed class VacancyAnalysis(AppDbContext db, ICurrentUser currentUser) : IVacancyAnalysis
{
    public async Task<IReadOnlyDictionary<int, IReadOnlyDictionary<RuleCode, int>>> ExplainAsync(
        int periodId, int? rosterId, IReadOnlyList<int> vacantSlotIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, IReadOnlyDictionary<RuleCode, int>>();
        if (!currentUser.CanManageExams || vacantSlotIds.Count == 0)
        {
            return result;
        }

        var slots = await db.RoomSessions.AsNoTracking().Where(item => vacantSlotIds.Contains(item.Id) && item.ExamSession.ExamPeriodId == periodId)
            .Select(item => new
            {
                item.Id,
                item.ExamSessionId,
                item.RequiredInvigilators,
                item.ExamSession.Date,
                item.ExamSession.StartTime,
                item.ExamSession.EndTime
            }).ToListAsync(cancellationToken);
        var staff = await db.Staff.AsNoTracking().Include(item => item.UnavailablePeriods)
            .Where(item => item.IsActive).ToListAsync(cancellationToken);
        var teaching = await AcademicDutyRules.TeachingWindowsAsync(db, cancellationToken);
        var profiles = staff.Select(item => AcademicDutyRules.Profile(item, teaching)).ToArray();
        var rows = await db.DutyAssignments.AsNoTracking().Where(item => item.RosterId == rosterId)
            .Select(item => new
            {
                item.StaffId,
                item.RoomSessionId,
                item.RoomSession.ExamSessionId,
                item.RoomSession.ExamSession.Date,
                item.RoomSession.ExamSession.StartTime,
                item.RoomSession.ExamSession.EndTime
            }).ToListAsync(cancellationToken);
        var duties = rows.GroupBy(item => item.StaffId).ToDictionary(group => group.Key, group => group.Select(item =>
            new AssignedDuty(item.StaffId, item.RoomSessionId, item.ExamSessionId, new TimeWindow(item.Date, item.StartTime, item.EndTime))).ToArray());

        var validator = new RuleValidator();
        foreach (var row in slots)
        {
            var slot = new DutySlot(row.Id, row.ExamSessionId, new TimeWindow(row.Date, row.StartTime, row.EndTime), row.RequiredInvigilators);
            result.Add(row.Id, profiles.SelectMany(item => validator.Validate(item, slot, duties.GetValueOrDefault(item.Id, [])).Violations)
                .GroupBy(item => item.Code).ToDictionary(group => group.Key, group => group.Count()));
        }
        return result;
    }
}
