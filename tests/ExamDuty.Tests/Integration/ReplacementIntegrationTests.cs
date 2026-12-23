using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class ReplacementIntegrationTests
{
    [Fact]
    [Trait("Req", "VS-07")]
    public async Task OverlappingReplacementIsRejectedAndValidReplacementIsAuditedAsync()
    {
        using var factory = new TestApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new IntegrationCurrentUser();
        var result = await new RosterAllocationService(db, user).GenerateAsync(false);
        Assert.True(result.IsSuccess, result.Error?.Message);

        var duties = await db.DutyAssignments.AsNoTracking()
            .Include(item => item.RoomSession).ThenInclude(item => item.ExamSession).ToListAsync();
        var current = duties.First(item => item.RoomSession.ExamSession.CourseCode == "SEN-311");
        var conflict = duties.First(item => item.RoomSession.ExamSession.CourseCode == "MAT-201");
        var service = new ReplacementService(db, user);

        var rejected = await service.ReplaceAsync(current.Id, conflict.StaffId, default);
        Assert.Equal("RuleViolation", rejected.Error?.Code);
        Assert.Contains("overlaps", rejected.Error!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(current.StaffId, await db.DutyAssignments.Where(item => item.Id == current.Id).Select(item => item.StaffId).SingleAsync());
        Assert.False(await db.AuditLogs.AnyAsync(item => item.Action == Core.Domain.AuditAction.DutyReplaced));

        var options = await service.GetCandidatesAsync(current.Id, default);
        var candidate = Assert.Single(options.Value!.Candidates, item => item.StaffId == conflict.StaffId);
        Assert.Contains(candidate.Violations, item => item.Code == Core.Rules.RuleCode.Overlap);
        var eligible = options.Value.Candidates.First(item => item.Violations.Count == 0);
        var accepted = await service.ReplaceAsync(current.Id, eligible.StaffId, default);
        Assert.True(accepted.IsSuccess, accepted.Error?.Message);
        var saved = await db.DutyAssignments.AsNoTracking().SingleAsync(item => item.Id == current.Id);
        Assert.Equal(eligible.StaffId, saved.StaffId);
        Assert.Equal(Core.Domain.AssignmentSource.Manual, saved.Source);
        Assert.True(await db.AuditLogs.AnyAsync(item => item.Action == Core.Domain.AuditAction.DutyReplaced));
    }
}
