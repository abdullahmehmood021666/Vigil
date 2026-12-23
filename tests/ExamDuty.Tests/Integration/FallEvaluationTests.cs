using System.Text;
using System.Text.Json;
using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Persistence.Seeding;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class FallEvaluationTests
{
    private static readonly string _input = Environment.GetEnvironmentVariable("VIGIL_FALL_JSON") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Vigil-Fall-2026.json");

    private sealed class PrivateDataFactAttribute : FactAttribute
    {
        public PrivateDataFactAttribute()
        {
            if (!File.Exists(_input))
            {
                Skip = "Set VIGIL_FALL_JSON to the private approved file.";
            }
        }
    }

    [PrivateDataFact]
    public void RejectsCorruptReferencesDuplicatesAndChangedBytes()
    {
        var bytes = File.ReadAllBytes(_input);
        var data = FallDataset.Read(bytes);
        var first = data.Scheduled[0];
        Assert.Throws<JsonException>(() => FallDataset.Read(Encoding.UTF8.GetBytes("{")));
        Assert.Throws<InvalidDataException>(() => FallDataset.Read([.. bytes, 32]));
        Assert.Throws<InvalidDataException>(() => FallDataset.Read(JsonSerializer.SerializeToUtf8Bytes(data with { SchemaVersion = 2 })));
        data.Scheduled[0] = first with { Instructor = "missing" };
        Assert.Contains(first.Id, Assert.Throws<InvalidDataException>(() =>
            FallDataset.Read(JsonSerializer.SerializeToUtf8Bytes(data))).Message);
        data.Rooms[1] = data.Rooms[0];
        Assert.Contains("duplicate room", Assert.Throws<InvalidDataException>(() =>
            FallDataset.Read(JsonSerializer.SerializeToUtf8Bytes(data))).Message);
    }

    [PrivateDataFact]
    public async Task PreservesBothLegacyInventoriesForIsolatedReplacementAsync()
    {
        using var factory = new TestApplicationFactory { AdministratorEmail = "owner@example.test" };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var loader = scope.ServiceProvider.GetRequiredService<FallEvaluation>();
        var file = await File.ReadAllBytesAsync(_input);
        foreach (var size in new[] { 10, 34 })
        {
            if (size == 34)
            {
                Assert.True((await new LegacyCampusFixture(db, new Administrator()).PrepareAsync(default)).IsSuccess);
            }
            Assert.Equal("Occupied", (await loader.LoadAsync(file, "", default)).Error?.Code);
            Assert.Equal(size, await db.Staff.CountAsync());
            Assert.Equal(2, await db.Users.CountAsync());
        }
    }

    private sealed class Administrator : ICurrentUser
    {
        public string Name => "Owner";
        public string Id => "test-owner";
        public bool IsCoordinator => false;
        public bool IsSuperAdministrator => true;
    }

    [PrivateDataFact]
    public async Task RehearseCombinedImportAndTwoPublicationsAsync()
    {
        using var factory = new TestApplicationFactory { SeedDemoData = false, AdministratorEmail = "owner@example.test" };
        var file = await File.ReadAllBytesAsync(_input);
        var sheet = Path.GetTempFileName();
        async Task<int> RunAsync()
        {
            using var loadScope = factory.Services.CreateScope();
            var result = await loadScope.ServiceProvider.GetRequiredService<FallEvaluation>().LoadAsync(file, sheet, default);
            Assert.True(result.IsSuccess, result.Error?.Message);
            return result.Value;
        }
        using var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var owner = await db.Users.SingleAsync();
        try
        {
            // A pre-existing file forces a failure after all records have been staged.
            await Assert.ThrowsAsync<IOException>(RunAsync);
            Assert.Equal(0, new FileInfo(sheet).Length);
            Assert.False(await db.ExamPeriods.AnyAsync());
            Assert.Equal(owner.Id, (await db.Users.SingleAsync()).Id);
            File.Delete(sheet);
            var results = await Task.WhenAll(RunAsync(), RunAsync());
            Assert.Equal(new[] { 0, 232 }, results.Order().ToArray());
            Assert.Equal(79, File.ReadLines(sheet).Count());
            Assert.Equal(78, File.ReadLines(sheet).Skip(1).Select(x => x.Split(',')[^1]).Distinct().Count());
        }
        finally
        {
            File.Delete(sheet);
        }
        Assert.Equal(1, await db.TimetableImports.CountAsync());
        Assert.Equal(79, await db.Users.CountAsync());
        Assert.Equal(78, await db.Users.CountAsync(x => x.RequiresPasswordChange));
        Assert.Equal(27, await db.AcademicCourses.CountAsync(x => x.Department.Code == "SE"));
        Assert.Equal(72, await db.ExaminationOfferings.CountAsync(x => x.SourcePage != null));
        var devOps = await db.ExamSessions.Include(x => x.RoomSessions).ThenInclude(x => x.Room)
            .SingleAsync(x => x.CourseCode == "SE-125" && x.Date == new DateOnly(2026, 12, 29));
        Assert.Equal(64, devOps.Students);
        Assert.Equal(4, devOps.RoomSessions.Sum(x => x.RequiredInvigilators));
        Assert.Equal(new[] { "L402", "L403" }, devOps.RoomSessions.Select(x => x.Room.Name).Order().ToArray());
        Assert.True(await db.ExaminationOfferings.AnyAsync(x => x.ExamSessionId == devOps.Id && x.SourceCell!.EndsWith("supplement")));
        var period = await db.ExamPeriods.SingleAsync();
        var actor = new IntegrationCurrentUser();
        var campus = new CampusService(db, actor);
        var grid = new CampusAvailability(db, new Administrator());
        Assert.Null(await new CampusAvailability(db, actor).ReadAsync(null, null, null, null, default));
        var opening = (await grid.ReadAsync(null, null, null, null, default))!;
        Assert.Equal("L", opening.Block.Code);
        Assert.Equal(19, opening.Tiles.Count(x => x.Status == "Available"));
        Assert.Equal("Maintenance", opening.Tiles.Single(x => x.Room.Name == "L110").Status);
        Assert.Equal("Booked", opening.Tiles.Single(x => x.Room.Name == "L105").Status);
        Assert.Equal(1, (await grid.ReadAsync("I", 5, null, "II", default))!.Floor);
        foreach (var (session, expected) in new[] { ("I", 210), ("II", 220), ("III", 224) })
        {
            var tiles = new List<GridTile>();
            foreach (var block in opening.Blocks)
            {
                for (var floor = 1; floor <= block.LastRoomNumber / 100; floor++)
                {
                    var current = (await grid.ReadAsync(block.Code, floor, period.StartDate, session, default))!;
                    Assert.Equal(22, current.Tiles.Length);
                    tiles.AddRange(current.Tiles);
                }
            }
            Assert.Equal(expected, tiles.Count(x => x.Status == "Available"));
            Assert.Equal(3, tiles.Count(x => x.Status == "Maintenance"));
            Assert.Equal(3, tiles.Count(x => x.Status == "Closed"));
            Assert.Equal("Closed", tiles.Single(x => x.Room.Name == "L322").Status);
        }
        var testRoom = opening.Tiles.First(x => x.Room.Name == "L101").Room;
        var testBooking = new ReservationInput(testRoom.Id, null, period.StartDate, new(11, 0), new(12, 0),
            RoomReservationKind.TemporaryClosure, "Grid boundary", null);
        var closure = await campus.ReserveAsync(testBooking, default);
        Assert.True(closure.IsSuccess);
        async Task<string> StatusAsync(string session) =>
            (await grid.ReadAsync("L", 1, period.StartDate, session, default))!.Tiles.Single(x => x.Room.Id == testRoom.Id).Status;
        Assert.Equal("Available", await StatusAsync("I"));
        Assert.Equal("Closed", await StatusAsync("II"));
        Assert.Equal("Booked", await StatusAsync("III"));
        Assert.True((await campus.RemoveReservationAsync(closure.Value, default)).IsSuccess);
        Assert.Equal("Available", await StatusAsync("II"));
        var repeat = await new CampusAllocation(db, actor).AssignAsync(period.Id, default);
        Assert.True(repeat.IsSuccess);
        Assert.Equal(0, repeat.Value);
        var exam = await db.ExamSessions.SingleAsync(x => x.CourseCode == "SE-127");
        var scheduling = new ScheduleSetupService(db, actor);
        var secondRoom = devOps.RoomSessions.Single(x => x.Room.Name == "L403");
        var secondRoomId = secondRoom.RoomId;
        Assert.True((await scheduling.ChangeRoomRequirementAsync(secondRoom.Id, null, default)).IsSuccess);
        Assert.Equal("StaffingMismatch", (await scheduling.AddRoomSessionAsync(new(devOps.Id, secondRoomId, 1))).Error?.Code);
        Assert.True((await scheduling.AddRoomSessionAsync(new(devOps.Id, secondRoomId, 2))).IsSuccess);
        Assert.Equal(4, await db.RoomSessions.Where(x => x.ExamSessionId == devOps.Id).SumAsync(x => x.RequiredInvigilators));
        var original = new ExamSessionInput(exam.CourseCode, exam.CourseTitle, exam.Date, exam.StartTime, exam.EndTime);
        Assert.Equal(new DateOnly(2026, 12, 28), original.Date);
        Assert.Equal("SectionOverlap", (await scheduling.UpdateSessionAsync(exam.Id, original with { Date = original.Date.AddDays(1) })).Error?.Code);
        Assert.True((await scheduling.UpdateSessionAsync(exam.Id, original with { Date = original.Date.AddDays(3) })).IsSuccess);
        Assert.Equal(0, await RunAsync());
        Assert.Equal(original.Date.AddDays(3), (await db.ExamSessions.AsNoTracking().SingleAsync(x => x.Id == exam.Id)).Date);
        Assert.True((await scheduling.UpdateSessionAsync(exam.Id, original)).IsSuccess);
        Assert.Equal("InsufficientSeats", (await campus.SaveRequirementsAsync(exam.Id, 37, null, default)).Error?.Code);
        Assert.Equal("InvalidRoom", (await campus.SaveRoomAsync(new(0, "L123", (await db.Buildings.SingleAsync(x => x.Code == "L")).Id,
            "Classroom", 72, 36, null, true, true, true), default)).Error?.Code);
        Assert.Empty(await db.DutyAssignments.ToArrayAsync());
        Assert.Equal("InstructorReservationRequired", (await campus.SaveInstructorPolicyAsync(period.Id, false, default)).Error?.Code);
        var generation = await new RosterAllocationService(db, actor).GenerateAsync(false);
        Assert.True(generation.IsSuccess, generation.Error?.Message);
        Assert.Empty(generation.Value!.Vacancies);
        Assert.Equal(384, generation.Value.Assignments.Count);
        var assigned = await db.DutyAssignments.AsNoTracking().Include(x => x.RoomSession).ThenInclude(x => x.ExamSession)
            .Include(x => x.Staff).ThenInclude(x => x.UnavailablePeriods).ToListAsync();
        Assert.All(assigned.GroupBy(x => x.StaffId), group => Assert.InRange(group.Count(), 1, 8));
        Assert.All(assigned.GroupBy(x => (x.StaffId, x.RoomSession.ExamSession.Date)), group => Assert.InRange(group.Count(), 1, 2));
        Assert.All(assigned, x => Assert.DoesNotContain(x.Staff.UnavailablePeriods, y =>
            y.Date == x.RoomSession.ExamSession.Date && y.StartTime == x.RoomSession.ExamSession.StartTime));
        var moved = assigned.First(x => x.RoomSession.ExamSessionId == exam.Id);
        var slot = moved.RoomSession;
        Assert.Equal("StaffingMismatch", (await scheduling.ChangeRoomRequirementAsync(slot.Id, 3, default)).Error?.Code);
        var absence = new UnavailablePeriod
        {
            StaffId = moved.StaffId,
            Date = original.Date.AddDays(3),
            StartTime = exam.StartTime,
            EndTime = exam.EndTime
        };
        db.UnavailablePeriods.Add(absence);
        await db.SaveChangesAsync();
        Assert.Equal("InvalidDuties", (await scheduling.UpdateSessionAsync(exam.Id, original with { Date = absence.Date })).Error?.Code);
        Assert.Equal(original.Date, (await db.ExamSessions.AsNoTracking().SingleAsync(x => x.Id == exam.Id)).Date);
        db.UnavailablePeriods.Remove(absence);
        await db.SaveChangesAsync();
        var duty = assigned.First();
        var replacements = new ReplacementService(db, actor);
        var teacher = await db.ExaminationOfferings.Where(x => x.ExamSessionId == duty.RoomSession.ExamSessionId)
            .Select(x => x.CourseOffering.InstructorId).FirstAsync();
        Assert.Equal("RuleViolation", (await replacements.ReplaceAsync(duty.Id, teacher, default)).Error?.Code);
        async Task ReplaceAsync()
        {
            var candidates = (await replacements.GetCandidatesAsync(duty.Id, default)).Value!.Candidates;
            var next = candidates.First(x => x.Violations.Count == 0);
            Assert.True((await replacements.ReplaceAsync(duty.Id, next.StaffId, default)).IsSuccess);
        }
        await ReplaceAsync();
        var publish = new PublishService(db, actor, sp.GetRequiredService<IRealtimeNotifier>(), sp.GetRequiredService<ILogger<PublishService>>());
        var held = await db.DutyAssignments.FirstAsync(x => x.Id != duty.Id);
        db.DutyAssignments.Remove(held);
        await db.SaveChangesAsync();
        Assert.Equal("IncompleteEvaluation", (await publish.PublishAsync(null, true, default)).Error?.Code);
        Assert.True((await new RosterAllocationService(db, actor).GenerateAsync(true)).IsSuccess);
        Assert.Equal(1, (await publish.PublishAsync(null, false, default)).Value);
        var first = (await publish.GetAsync(1, default)).Value!;
        Assert.Equal(384, first.Duties.Count);
        Assert.Equal("PeriodNotEditable", (await scheduling.UpdateSessionAsync(exam.Id, original)).Error?.Code);
        Assert.True((await publish.StartRevisionAsync(default)).IsSuccess);
        await ReplaceAsync();
        Assert.Equal(2, (await publish.PublishAsync(null, false, default)).Value);
        Assert.Single((await publish.CompareAsync(1, 2, default)).Value!.Added);
        Assert.Equal(first.Duties.ToArray(), (await publish.GetAsync(1, default)).Value!.Duties.ToArray());
        Assert.Equal(2, await db.Notifications.CountAsync());
        Assert.Equal(0, await RunAsync());
        Assert.Equal(384, await db.DutyAssignments.CountAsync());
        db.ChangeTracker.Clear();
        var rosterId = await db.Rosters.Select(x => x.Id).SingleAsync();
        var allocation = new RosterAllocationService(db, actor);
        Assert.Equal("PeriodNotEditable", (await allocation.ResetAsync(rosterId, 2, 384, default)).Error?.Code);
        Assert.True((await publish.StartRevisionAsync(default)).IsSuccess);
        var campusAllocation = new CampusAllocation(db, actor);
        Assert.Equal("DraftDutiesExist", (await campusAllocation.ChangeAsync(period.Id, "reset", 232, default)).Error?.Code);
        Assert.Equal("DraftChanged", (await allocation.ResetAsync(rosterId, 2, 383, default)).Error?.Code);
        Assert.Equal(384, (await allocation.ResetAsync(rosterId, 2, 384, default)).Value);
        Assert.Equal(768, await db.PublishedDuties.CountAsync());
        Assert.Equal(2, await db.RosterVersions.CountAsync());
        Assert.False(await db.DutyAssignments.AnyAsync());
        await db.Rooms.ExecuteUpdateAsync(x => x.SetProperty(r => r.IsActive, false));
        Assert.Equal("RoomShortage", (await campusAllocation.ChangeAsync(period.Id, "reallocate", 232, default)).Error?.Code);
        Assert.Equal(232, await db.RoomSessions.CountAsync());
        Assert.Equal(232, (await campusAllocation.ChangeAsync(period.Id, "reset", 232, default)).Value);
        Assert.Equal(188, await db.ExamSessions.CountAsync());
        Assert.Equal(31, await db.RoomReservations.CountAsync());
        Assert.False(await db.RoomSessions.AnyAsync());
        Assert.False(File.Exists(sheet));
    }
}
