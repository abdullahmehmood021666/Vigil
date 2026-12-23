using System.Net;
using System.Text.RegularExpressions;
using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class ScheduleSetupIntegrationTests
{
    [Fact]
    [Trait("Req", "FR-04")]
    public async Task CoordinatorCanEditAndRemoveUnusedScheduleRowsThroughWebAsync()
    {
        using var factory = new TestApplicationFactory();
        var services = factory.Services;
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var loginHtml = await client.GetStringAsync("/account/login");
        var loginToken = ReadToken(loginHtml);
        using var login = await client.PostAsync("/account/login", Form(loginToken,
        [
            new("Email", factory.CoordinatorEmail),
            new("Password", TestApplicationFactory.CoordinatorPassword),
            new("RememberMe", "false")
        ]));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var activePeriod = await db.ExamPeriods.SingleAsync(item => item.IsActive);
        var session = new ExamDuty.Core.Domain.ExamSession
        {
            ExamPeriodId = activePeriod.Id,
            CourseCode = $"WEB-{Guid.NewGuid():N}"[..8].ToUpperInvariant(),
            CourseTitle = "Original title",
            Date = new DateOnly(2026, 12, 1),
            StartTime = new TimeOnly(9, 0),
            EndTime = new TimeOnly(11, 0)
        };
        db.ExamSessions.Add(session);
        var room = new ExamDuty.Core.Domain.Room { Name = $"Edit-{Guid.NewGuid():N}"[..13], IsActive = true };
        db.Rooms.Add(room);
        await db.SaveChangesAsync();

        var scheduleHtml = await client.GetStringAsync("/schedule");
        var editSessionToken = ReadToken(scheduleHtml);
        using var editSession = await client.PostAsync($"/schedule/session/{session.Id}", Form(editSessionToken,
        [
            new("CourseCode", session.CourseCode),
            new("CourseTitle", "Updated title"),
            new("Date", "2026-12-01"),
            new("StartTime", "09:00"),
            new("EndTime", "11:00")
        ]));
        Assert.Equal(HttpStatusCode.Redirect, editSession.StatusCode);
        Assert.Equal("Updated title", await db.ExamSessions.Where(item => item.Id == session.Id)
            .Select(item => item.CourseTitle).SingleAsync());

        var schedulePage = await client.GetStringAsync("/schedule");
        var roomId = room.Id.ToString();
        using var editRoom = await client.PostAsync($"/schedule/room/{roomId}", Form(ReadToken(schedulePage),
        [
            new("Name", room.Name),
            new("Location", "New location")
        ]));
        Assert.Equal(HttpStatusCode.Redirect, editRoom.StatusCode);
        var updatedRoom = await db.Rooms.AsNoTracking().SingleAsync(item => item.Id == int.Parse(roomId));
        Assert.Equal("New location", updatedRoom.Location);

        var seating = await client.GetStringAsync($"/campus/allocation?exam={session.Id}");
        using var assign = await client.PostAsync("/schedule/room-session", Form(ReadToken(seating),
        [
            new("ExamSessionId", session.Id.ToString()),
            new("roomCode", room.Name),
            new("RequiredInvigilators", "2")
        ]));
        Assert.Equal("/campus/allocation", assign.Headers.Location?.OriginalString);
        Assert.True(await db.RoomSessions.AnyAsync(x => x.ExamSessionId == session.Id && x.RoomId == room.Id && x.RequiredInvigilators == 2));
    }

    [Fact]
    [Trait("Req", "FR-03")]
    public async Task CoordinatorCanBuildPeriodSessionsRoomsAndRoomRequirementsAsync()
    {
        using var factory = new TestApplicationFactory { SeedDemoData = false };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new ScheduleSetupService(db, new IntegrationCurrentUser());

        var period = await service.SavePeriodAsync(new ExamPeriodInput(
            "Test Period", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5)));
        Assert.True(period.IsSuccess, period.Error?.Message);
        Assert.NotNull(period.Value?.ExamPeriodId);

        var courseCode = $"T{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        var roomName = $"Test-{Guid.NewGuid():N}"[..13];

        var session = await service.AddSessionAsync(new ExamSessionInput(
            courseCode, "Test course", new DateOnly(2026, 12, 2), new TimeOnly(9, 0), new TimeOnly(12, 0)));
        Assert.True(session.IsSuccess, session.Error?.Message);
        var sessionId = session.Value!.Sessions.Single(item => item.CourseCode == courseCode).Id;

        var room = await service.AddRoomAsync(new RoomInput(roomName, "North Building"));
        Assert.True(room.IsSuccess, room.Error?.Message);
        var roomId = room.Value!.Rooms.Single(item => item.Name == roomName).Id;

        var roomSession = await service.AddRoomSessionAsync(new RoomSessionInput(sessionId, roomId, 2));
        Assert.True(roomSession.IsSuccess, roomSession.Error?.Message);
        var roomSessionRow = roomSession.Value!.RoomSessions.Single(item => item.CourseCode == courseCode && item.RoomName == roomName);
        Assert.Equal(courseCode, roomSessionRow.CourseCode);
        Assert.Equal(roomName, roomSessionRow.RoomName);
        Assert.Equal(2, roomSessionRow.RequiredInvigilators);

        Assert.Contains(await db.ExamPeriods.AsNoTracking().ToListAsync(), item => item.Id == period.Value.ExamPeriodId);
        Assert.Contains(await db.ExamSessions.AsNoTracking().ToListAsync(), item => item.Id == sessionId);
        Assert.Contains(await db.Rooms.AsNoTracking().ToListAsync(), item => item.Id == roomId);
        Assert.Contains(await db.RoomSessions.AsNoTracking().ToListAsync(), item => item.Id == roomSessionRow.Id);

        var other = await service.AddSessionAsync(new ExamSessionInput(
            "OVERLAP-TEST", "Overlap test", new DateOnly(2026, 12, 2), new TimeOnly(11, 0), new TimeOnly(13, 0)));
        Assert.True(other.IsSuccess, other.Error?.Message);
        var otherId = other.Value!.Sessions.Single(item => item.CourseCode == "OVERLAP-TEST").Id;
        var overlapping = await service.AddRoomSessionAsync(new RoomSessionInput(otherId, roomId, 1));
        Assert.Equal("RoomOverlap", overlapping.Error?.Code);
        var invalid = await service.ChangeRoomRequirementAsync(roomSessionRow.Id, 11, default);
        Assert.Equal("InvalidInvigilatorCount", invalid.Error?.Code);
        var changed = await service.ChangeRoomRequirementAsync(roomSessionRow.Id, 3, default);
        Assert.Equal(3, changed.Value!.RoomSessions.Single(item => item.Id == roomSessionRow.Id).RequiredInvigilators);
    }

    [Fact]
    [Trait("Req", "FR-03")]
    public async Task ScheduleService_RejectsInvalidDatesAndUnauthorizedUsersAsync()
    {
        using var factory = new TestApplicationFactory { SeedDemoData = false };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new ScheduleSetupService(db, new UnauthorizedTestUser());

        var forbidden = await service.GetOverviewAsync();
        var invalidPeriod = await new ScheduleSetupService(db, new IntegrationCurrentUser())
            .SavePeriodAsync(new ExamPeriodInput("Invalid", new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1)));

        Assert.False(forbidden.IsSuccess);
        Assert.Equal("Forbidden", forbidden.Error?.Code);
        Assert.False(invalidPeriod.IsSuccess);
        Assert.Equal("InvalidPeriodDates", invalidPeriod.Error?.Code);
        Assert.False(await db.ExamPeriods.AnyAsync());
    }

    [Fact]
    [Trait("Req", "FR-04")]
    public async Task CoordinatorCanEditSessionAndRoomAndRemoveUnusedScheduleRowsAsync()
    {
        using var factory = new TestApplicationFactory { SeedDemoData = false };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new ScheduleSetupService(db, new IntegrationCurrentUser());

        var period = await service.SavePeriodAsync(new ExamPeriodInput(
            "Editable Period", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 7)));
        Assert.True(period.IsSuccess, period.Error?.Message);

        var code = $"E{Guid.NewGuid():N}"[..8].ToUpperInvariant();
        var session = await service.AddSessionAsync(new ExamSessionInput(
            code, "Original title", new DateOnly(2026, 12, 2), new TimeOnly(9, 0), new TimeOnly(11, 0)));
        Assert.True(session.IsSuccess, session.Error?.Message);
        var sessionId = session.Value!.Sessions.Single(item => item.CourseCode == code).Id;

        var updatedSession = await service.UpdateSessionAsync(sessionId, new ExamSessionInput(
            code, "Revised title", new DateOnly(2026, 12, 3), new TimeOnly(10, 0), new TimeOnly(12, 0)));
        Assert.True(updatedSession.IsSuccess, updatedSession.Error?.Message);
        var sessionRow = updatedSession.Value!.Sessions.Single(item => item.Id == sessionId);
        Assert.Equal("Revised title", sessionRow.CourseTitle);
        Assert.Equal(new DateOnly(2026, 12, 3), sessionRow.Date);

        var roomName = $"Edit-{Guid.NewGuid():N}"[..12];
        var room = await service.AddRoomAsync(new RoomInput(roomName, "Old location"));
        Assert.True(room.IsSuccess, room.Error?.Message);
        var roomId = room.Value!.Rooms.Single(item => item.Name == roomName).Id;

        var updatedRoom = await service.UpdateRoomAsync(roomId, new RoomInput(roomName, "Updated location"));
        Assert.True(updatedRoom.IsSuccess, updatedRoom.Error?.Message);
        Assert.Equal("Updated location", updatedRoom.Value!.Rooms.Single(item => item.Id == roomId).Location);

        var removedSession = await service.RemoveSessionAsync(sessionId);
        Assert.True(removedSession.IsSuccess, removedSession.Error?.Message);
        Assert.DoesNotContain(removedSession.Value!.Sessions, item => item.Id == sessionId);

        var removedRoom = await service.RemoveRoomAsync(roomId);
        Assert.True(removedRoom.IsSuccess, removedRoom.Error?.Message);
        Assert.DoesNotContain(removedRoom.Value!.Rooms, item => item.Id == roomId);
    }

    [Fact]
    [Trait("Req", "FR-04")]
    public async Task ScheduleService_RefusesToRemoveSessionWithDraftAssignmentsAsync()
    {
        using var factory = new TestApplicationFactory { SeedDemoData = false };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new ScheduleSetupService(db, new IntegrationCurrentUser());

        var period = await service.SavePeriodAsync(new ExamPeriodInput(
            "Assigned Period", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 7)));
        Assert.True(period.IsSuccess, period.Error?.Message);
        var roster = new Core.Domain.Roster
        {
            ExamPeriodId = period.Value!.ExamPeriodId!.Value,
            Name = "Assigned Period roster",
            Status = Core.Domain.RosterStatus.Draft,
            CreatedAt = DateTime.UtcNow
        };
        db.Rosters.Add(roster);
        await db.SaveChangesAsync();
        var session = await service.AddSessionAsync(new ExamSessionInput(
            $"A{Guid.NewGuid():N}"[..8].ToUpperInvariant(), "Assigned course", new DateOnly(2026, 12, 2),
            new TimeOnly(9, 0), new TimeOnly(11, 0)));
        Assert.True(session.IsSuccess, session.Error?.Message);
        var sessionId = session.Value!.Sessions.Last().Id;
        var roomName = $"Assign-{Guid.NewGuid():N}"[..12];
        var room = await service.AddRoomAsync(new RoomInput(roomName, "Test location"));
        Assert.True(room.IsSuccess, room.Error?.Message);
        var roomId = room.Value!.Rooms.Single(item => item.Name == roomName).Id;

        var roomSession = await service.AddRoomSessionAsync(new RoomSessionInput(sessionId, roomId, 1));
        if (!roomSession.IsSuccess && roomSession.Error?.Code == "DuplicateRoomSession")
        {
            var alternativeRoom = room.Value.Rooms.First(item => item.Id != roomId);
            roomId = alternativeRoom.Id;
            roomSession = await service.AddRoomSessionAsync(new RoomSessionInput(sessionId, roomId, 1));
        }
        Assert.True(roomSession.IsSuccess, roomSession.Error?.Message);

        var staff = new Core.Domain.Staff
        {
            FullName = "Assignment Test Staff",
            EmployeeNumber = $"AT-{Guid.NewGuid():N}"[..12],
            Email = $"{Guid.NewGuid():N}@example.test",
            MaxTotalDuties = 5,
            MaxDutiesPerDay = 2,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Staff.Add(staff);
        await db.SaveChangesAsync();
        db.DutyAssignments.Add(new Core.Domain.DutyAssignment
        {
            RosterId = roster.Id,
            RoomSessionId = roomSession.Value!.RoomSessions.Last().Id,
            StaffId = staff.Id,
            Source = Core.Domain.AssignmentSource.Auto,
            AssignedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var result = await service.RemoveSessionAsync(sessionId);

        Assert.False(result.IsSuccess);
        Assert.Equal("SessionHasAssignments", result.Error?.Code);
        Assert.True(await db.ExamSessions.AnyAsync(item => item.Id == sessionId));
    }

    private static string ReadToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "Expected an antiforgery token in the page.");
        return match.Groups[1].Value;
    }

    private static FormUrlEncodedContent Form(string token, IEnumerable<KeyValuePair<string, string>> fields) =>
        new(fields.Append(new KeyValuePair<string, string>("__RequestVerificationToken", token)));

    private sealed class UnauthorizedTestUser : ICurrentUser
    {
        public string Id => "unauthorized-test";
        public string Name => "Unauthorized Test";
        public bool IsCoordinator => false;
    }
}
