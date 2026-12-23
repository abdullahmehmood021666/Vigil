using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class AcademicCampusIntegrationTests
{
    [Fact]
    public async Task Timetable_ReviewsConflictAndCommitsOnlyOnceAsync()
    {
        using var factory = new TestApplicationFactory { SeedDemoData = false };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var source = SyntheticTimetable();
        var service = new TimetableService(db, new IntegrationCurrentUser());

        Assert.Equal("InvalidDataset", (await service.PreviewAsync(source with { End = source.Start }, false, default)).Error?.Code);
        Assert.Equal("DuplicateEntry", (await service.PreviewAsync(source with { Entries = [.. source.Entries, source.Entries[0]] },
            false, default)).Error?.Code);
        var review = (await service.PreviewAsync(source, false, default)).Value!;
        Assert.Equal((4, 4, 3, 4), (review.Faculty, review.Courses, review.Sections, review.Selected.Count));
        Assert.Contains(review.Warnings, warning => warning.Contains("DEMO-7C", StringComparison.Ordinal));
        Assert.Contains(review.Warnings, warning => warning.Contains("Printed classification", StringComparison.Ordinal));
        Assert.Equal("UnresolvedTimetable", (await service.ImportAsync(source, false, true, false, default)).Error?.Code);
        Assert.Equal("UnresolvedTimetable", (await service.ImportAsync(source, true, false, false, default)).Error?.Code);
        Assert.Empty(await db.Staff.ToListAsync());
        Assert.Empty(await db.ExamPeriods.ToListAsync());

        var result = await service.ImportAsync(source, true, true, false, default);
        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(4, await db.Staff.CountAsync());
        Assert.Equal(4, await db.AcademicCourses.CountAsync());
        Assert.Equal(3, await db.ClassSections.CountAsync());
        Assert.Equal(4, await db.CourseOfferings.CountAsync());
        Assert.Equal(3, await db.ExamSessions.CountAsync());
        Assert.Equal(3, await db.ExaminationOfferings.CountAsync());
        Assert.False(await db.ExamSessions.AnyAsync(item => item.Students != null));
        Assert.False(await db.Staff.AnyAsync(item => item.Email != null || item.UserId != null));
        var unresolved = await db.CourseOfferings.SingleAsync(item => item.Course.Title == "Demo Networks" && item.Section.Code == "DEMO-7C");
        var scheduling = new CampusService(db, new IntegrationCurrentUser());
        var examDay = new DateOnly(2026, 12, 29);
        Assert.Equal("SectionOverlap", (await scheduling.ScheduleOfferingAsync(unresolved.Id, examDay, source.Start, source.End, default)).Error?.Code);
        var added = await scheduling.ScheduleOfferingAsync(unresolved.Id, examDay, new TimeOnly(9, 0), new TimeOnly(11, 0), default);
        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal("AlreadyScheduled", (await scheduling.ScheduleOfferingAsync(unresolved.Id, examDay, new TimeOnly(9, 0), new TimeOnly(11, 0), default)).Error?.Code);
        Assert.Equal("DuplicateImport", (await service.ImportAsync(source, true, true, false, default)).Error?.Code);
        Assert.True((await service.PreviewAsync(source, true, default)).Value!.AlreadyImported);
        Assert.Equal(1, await db.TimetableImports.CountAsync());
    }

    [Fact]
    public async Task CampusAllocation_EnforcesOccupancyThenPublishesAsync()
    {
        using var factory = new TestApplicationFactory { SeedDemoData = false };
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();
        var administrator = new CampusAdministrator();
        var operations = new IntegrationCurrentUser();
        var source = SyntheticTimetable();
        var import = await new TimetableService(db, operations).ImportAsync(source, true, true, true, default);
        Assert.True(import.IsSuccess, import.Error?.Message);
        var rooms = new CampusAllocation(db, operations);
        Assert.Equal("RoomShortage", (await rooms.AssignAsync(import.Value, default)).Error?.Code);
        Assert.Empty(await db.RoomSessions.ToListAsync());

        var demo = new LegacyCampusFixture(db, administrator);
        Assert.Equal(30, (await demo.PrepareAsync(default)).Value);
        Assert.Equal("DemoExists", (await demo.PrepareAsync(default)).Error?.Code);
        Assert.Equal(28, await db.RoomReservations.CountAsync());
        var activeRoom = await db.Rooms.SingleAsync(item => item.Name == "E101");
        await using var otherScope = factory.Services.CreateAsyncScope();
        var alternateDb = otherScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var block = new ReservationInput(activeRoom.Id, null, new DateOnly(2026, 12, 27), new TimeOnly(12, 0),
            new TimeOnly(13, 0), RoomReservationKind.Maintenance, "Concurrent reservation fixture", null);
        var competing = await Task.WhenAll(new CampusService(db, operations).ReserveAsync(block, default),
            new CampusService(alternateDb, administrator).ReserveAsync(block, default));
        Assert.Single(competing, result => result.IsSuccess);
        Assert.Single(competing, result => result.Error?.Code == "RoomOccupied");
        Assert.Equal(24, await db.Staff.CountAsync(item => item.EmployeeNumber.StartsWith("DEMO-CAMPUS-")));
        Assert.Equal(4 + 24, await db.Staff.CountAsync());

        var campus = new CampusService(db, operations);
        var eBlock = await db.Buildings.SingleAsync(item => item.Code == "E");
        var conflicting = new CampusRoomInput(0, "E101", eBlock.Id, "Classroom", 72, 36, null, true, true, false);
        Assert.Equal("DuplicateRoom", (await campus.SaveRoomAsync(conflicting, default)).Error?.Code);
        Assert.Equal("InvalidRoom", (await campus.SaveRoomAsync(conflicting with { Code = "E523" }, default)).Error?.Code);

        var day = new DateOnly(2026, 12, 26);
        var exam = await db.ExamSessions.OrderBy(item => item.Id).FirstAsync(item => item.Date == day);
        var options = await campus.OptionsAsync(exam, default);
        Assert.Contains(options, item => item.Status == "Reserved by a department");
        Assert.Contains(options, item => item.Status == "Maintenance");
        Assert.Contains(options, item => item.Status == "Department restricted");
        Assert.Contains(options, item => item.Status == "Inactive");
        Assert.Contains(options, item => item.Status == "Available");

        var seated = await rooms.AssignAsync(import.Value, default);
        Assert.True(seated.IsSuccess, seated.Error?.Message);
        Assert.True(seated.Value > 0);
        Assert.Equal(0, (await rooms.AssignAsync(import.Value, default)).Value);
        var assignments = await db.RoomSessions.AsNoTracking().Include(item => item.ExamSession).Include(item => item.Room).ToListAsync();
        Assert.All(assignments.GroupBy(item => item.ExamSessionId), group =>
            Assert.True(group.Sum(item => item.Room.ExamCapacity) >= group.First().ExamSession.Students));
        Assert.All(assignments.GroupBy(item => (item.RoomId, item.ExamSession.Date)), group => Assert.Single(group));

        var slot = assignments.First();
        var conflict = await campus.ReserveAsync(new(slot.RoomId, null, slot.ExamSession.Date, slot.ExamSession.StartTime,
            slot.ExamSession.EndTime, RoomReservationKind.Maintenance, "Overlapping maintenance", null), default);
        Assert.Equal("RoomOccupied", conflict.Error?.Code);

        var generated = await new RosterAllocationService(db, operations).GenerateAsync(false);
        Assert.True(generated.IsSuccess, generated.Error?.Message);
        Assert.True(await db.DutyAssignments.AnyAsync());
        var invalidFaculty = await db.DutyAssignments.Where(item => db.ExaminationOfferings.Any(teaching =>
            teaching.CourseOffering.InstructorId == item.StaffId && teaching.ExamSession.Date == item.RoomSession.ExamSession.Date
            && teaching.ExamSession.StartTime < item.RoomSession.ExamSession.EndTime
            && teaching.ExamSession.EndTime > item.RoomSession.ExamSession.StartTime)).CountAsync();
        Assert.Equal(0, invalidFaculty);

        var publish = new PublishService(db, operations, provider.GetRequiredService<IRealtimeNotifier>(), provider.GetRequiredService<ILogger<PublishService>>());
        var first = await publish.PublishAsync("Academic integration", true, default);
        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.Equal(1, first.Value);
        Assert.True((await publish.StartRevisionAsync(default)).IsSuccess);
        Assert.Equal(2, (await publish.PublishAsync("Academic revision", true, default)).Value);
        Assert.Equal(2, await db.RosterVersions.CountAsync());
    }

    [Fact]
    public async Task CatalogSemesterAndOfferingResetAreScopedAsync()
    {
        const string adminEmail = "catalog-test@example.test";
        using var factory = new TestApplicationFactory { SeedDemoData = false, AdministratorEmail = adminEmail };
        using var browser = factory.CreateClient();
        string Token(string html) => System.Text.RegularExpressions.Regex.Match(html,
            """name="__RequestVerificationToken"[^>]*value="([^"]+)""").Groups[1].Value;
        var form = await browser.GetStringAsync("/account/login?experience=admin");
        using var login = await browser.PostAsync("/account/login", new FormUrlEncodedContent([
            new("Email", adminEmail), new("Password", TestApplicationFactory.CoordinatorPassword),
            new("__RequestVerificationToken", Token(form))]));
        login.EnsureSuccessStatusCode();

        async Task<string> PostAsync(string url, string html, params KeyValuePair<string, string>[] fields)
        {
            using var response = await browser.PostAsync(url, new FormUrlEncodedContent([
                .. fields, new("__RequestVerificationToken", Token(html))
            ]));
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        var term = await browser.GetStringAsync("/academic/semesters?term=spring");
        var ensured = await PostAsync("/academic/semesters/ensure", term, new KeyValuePair<string, string>("term", "spring"));
        Assert.Contains("Semester 8", ensured);
        Assert.DoesNotContain("<th scope=\"row\">Semester 1", ensured);
        var again = await PostAsync("/academic/semesters/ensure", ensured, new KeyValuePair<string, string>("term", "summer"));
        Assert.Contains("0 missing", again);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var original = SyntheticTimetable();
        Assert.True((await new TimetableService(db, new IntegrationCurrentUser()).ImportAsync(original, true, true, true, default)).IsSuccess);
        var department = await db.Departments.SingleAsync();
        var offerings = await db.CourseOfferings.CountAsync();
        var firstOffering = await db.CourseOfferings.OrderBy(x => x.Id).FirstAsync();
        var duplicate = await PostAsync("/academic/offerings", await browser.GetStringAsync("/academic/offerings"),
            new("ReferenceId", firstOffering.CourseId.ToString()), new("SectionId", firstOffering.SectionId.ToString()),
            new("InstructorId", firstOffering.InstructorId.ToString()));
        Assert.Contains("Open the existing offering", duplicate);
        Assert.Equal(offerings, await db.CourseOfferings.CountAsync());
        var termPage = await browser.GetStringAsync($"/academic/offerings/reset?department={department.Id}&scope=summer");
        Assert.Contains("Reset is unavailable", termPage);
        var rejected = await PostAsync("/academic/offerings/reset", await browser.GetStringAsync("/academic/offerings"),
            new("department", department.Id.ToString()), new("scope", "summer"), new("confirmation", "RESET"), new("eligible", offerings.ToString()));
        Assert.Contains("contains scheduled offerings", rejected);
        Assert.Equal(offerings, await db.CourseOfferings.CountAsync());
        Assert.Equal(8, await db.AcademicSemesters.CountAsync());

        var semester = await db.AcademicSemesters.SingleAsync(x => x.Name == "Semester 6");
        var course = await db.AcademicCourses.OrderBy(x => x.Id).FirstAsync();
        var instructor = await db.Staff.OrderBy(x => x.Id).FirstAsync();
        var unlinked = new CourseOffering
        {
            CourseId = course.Id,
            Section = new ClassSection { Code = "QA-6", SemesterId = semester.Id, DepartmentId = department.Id },
            InstructorId = instructor.Id
        };
        db.CourseOfferings.Add(unlinked);
        await db.SaveChangesAsync();
        var preview = await browser.GetStringAsync($"/academic/offerings/reset?department={department.Id}&scope=6");
        Assert.Contains("1 unlinked relationships eligible", preview);
        Assert.True(await db.CourseOfferings.AnyAsync(x => x.Id == unlinked.Id));
        var resetResponse = await PostAsync("/academic/offerings/reset", preview,
            new("department", department.Id.ToString()), new("scope", "6"), new("confirmation", "RESET"), new("eligible", "1"));
        Assert.Contains("Removed 1 unlinked offerings", resetResponse);
        Assert.False(await db.CourseOfferings.AnyAsync(x => x.Id == unlinked.Id));
        Assert.Equal(offerings, await db.CourseOfferings.CountAsync());
    }

    private static TimetableDataset SyntheticTimetable() => new(
        "Fictional integration timetable", "DEMO-ACADEMIC", "Demonstration studies", "synthetic-timetable.json",
        new string('a', 64), "Fictional exam timetable", "Draft", "Reviewed", "Afternoon", new(15, 15), new(17, 45), null,
        [
            new(1, "DEMO-1A", new(2026, 12, 26), "Demo Systems", "Demo Instructor 01", "A1", false),
            new(1, "DEMO-2A", new(2026, 12, 28), "Demo Design", "Demo Instructor 02", "A2", false),
            new(2, "DEMO-7C", new(2026, 12, 29), "Demo Data", "Demo Instructor 03", "B1", false),
            new(2, "DEMO-7C", new(2026, 12, 29), "Demo Networks", "Demo Instructor 04", "B2", true)
        ]);

    private sealed class CampusAdministrator : ICurrentUser
    {
        public string Id => "campus-test-admin";
        public string Name => "Campus Test Administrator";
        public bool IsCoordinator => false;
        public bool IsSuperAdministrator => true;
    }
}
