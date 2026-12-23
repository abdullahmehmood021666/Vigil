using System.Net;
using System.Text.RegularExpressions;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class RosterAllocationIntegrationTests
{
    [Fact]
    [Trait("Req", "FR-05")]
    public async Task GenerateAsync_WithoutCoordinator_ReturnsForbiddenAsync()
    {
        using var factory = new Support.TestApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var service = new Infrastructure.Services.RosterAllocationService(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            new UnauthorizedTestUser());

        var result = await service.GenerateAsync(keepExisting: false);

        Assert.False(result.IsSuccess);
        Assert.Equal("Forbidden", result.Error?.Code);
    }

    [Fact]
    [Trait("Req", "FR-05")]
    public async Task GenerateAsync_CreatesRosterAndPersistsAllocatorOutputAsync()
    {
        using var factory = new Support.TestApplicationFactory();
        var services = factory.Services;
        using var scope = services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.StartsWith("VigilTests_", db.Database.GetDbConnection().Database);
        var service = new Infrastructure.Services.RosterAllocationService(
            db,
            new Support.IntegrationCurrentUser());

        var assignmentCountBefore = await db.DutyAssignments.CountAsync();
        var result = await service.GenerateAsync(keepExisting: false);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.NotNull(result.Value);
        var roster = await db.Rosters.AsNoTracking()
            .SingleAsync(item => item.ExamPeriodId == 1);
        Assert.Equal(Core.Domain.RosterStatus.Draft, roster.Status);
        var rosterAssignments = await db.DutyAssignments.AsNoTracking()
            .Where(item => item.RosterId == roster.Id)
            .Select(item => new { item.RoomSessionId, item.StaffId })
            .ToListAsync();
        var expectedPairs = result.Value.Assignments
            .Select(item => (item.RoomSessionId, item.StaffId))
            .ToHashSet();
        var unexpectedPairs = rosterAssignments
            .Select(item => (item.RoomSessionId, item.StaffId))
            .Where(pair => !expectedPairs.Contains(pair))
            .ToArray();
        Assert.True(
            result.Value.Assignments.Count == rosterAssignments.Count,
            $"Database '{db.Database.GetDbConnection().Database}': expected {result.Value.Assignments.Count}, persisted {rosterAssignments.Count}; all assignments before generation: {assignmentCountBefore}; unexpected pairs: {string.Join(", ", unexpectedPairs)}.");
        Assert.Equal(
            result.Value.Assignments.Select(item => (item.RoomSessionId, item.StaffId)).OrderBy(item => item.RoomSessionId).ThenBy(item => item.StaffId),
            rosterAssignments.Select(item => (item.RoomSessionId, item.StaffId)).OrderBy(item => item.RoomSessionId).ThenBy(item => item.StaffId));

        var secondResult = await service.GenerateAsync(keepExisting: true);
        Assert.True(secondResult.IsSuccess, secondResult.Error?.Message);
        var secondPersistedAssignments = await db.DutyAssignments.AsNoTracking()
            .Where(item => item.RosterId == roster.Id)
            .Select(item => new { item.RoomSessionId, item.StaffId })
            .ToListAsync();
        Assert.Equal(secondResult.Value!.Assignments.Count, secondPersistedAssignments.Count);
        Assert.Equal(
            secondResult.Value.Assignments.Select(item => (item.RoomSessionId, item.StaffId)).OrderBy(item => item.RoomSessionId).ThenBy(item => item.StaffId),
            secondPersistedAssignments.Select(item => (item.RoomSessionId, item.StaffId)).OrderBy(item => item.RoomSessionId).ThenBy(item => item.StaffId));
    }

    [Fact]
    [Trait("Req", "FR-08")]
    public async Task CoordinatorRosterPage_ShowsRoomTimeBoardAndAssignmentsAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var loginPage = await client.GetStringAsync("/account/login");
        var token = Regex.Match(loginPage, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        using var loginResponse = await client.PostAsync("/account/login", new FormUrlEncodedContent(
        [
            new("Email", factory.CoordinatorEmail),
            new("Password", TestApplicationFactory.CoordinatorPassword),
            new("RememberMe", "false"),
            new("__RequestVerificationToken", token)
        ]));
        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);

        var rosterPage = await client.GetAsync("/roster");
        var html = await rosterPage.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, rosterPage.StatusCode);
        Assert.Contains("Roster board", html);
        Assert.Contains("Rooms against exam times", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SEN-311", html);
        Assert.Contains("Room 1", html);
    }

    private sealed class UnauthorizedTestUser : Core.Abstractions.ICurrentUser
    {
        public string Id => "unauthorized-test";
        public string Name => "Unauthorized Test";
        public bool IsCoordinator => false;
    }
}
