using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace ExamDuty.Tests.Integration;

public sealed class ReleasePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Req", "NFR-07")]
    public async Task SqlAllocationAndRosterPagesMeetTargetsAsync()
    {
        using var factory = new TestApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var period = await db.ExamPeriods.SingleAsync();
        var start = period.StartDate;
        period.EndDate = start.AddDays(24);
        var rooms = await db.Rooms.OrderBy(room => room.Id).Take(3).ToArrayAsync();
        var existingSlots = await db.RoomSessions.ToArrayAsync();
        var existingSessions = await db.ExamSessions.ToArrayAsync();
        db.RoomSessions.RemoveRange(existingSlots);
        db.ExamSessions.RemoveRange(existingSessions);
        for (var index = 10; index < 60; index++)
        {
            db.Staff.Add(new Staff
            {
                FullName = $"Performance staff {index + 1}",
                Email = $"performance{index}@example.test",
                EmployeeNumber = $"PERF-{index}",
                MaxTotalDuties = 20,
                MaxDutiesPerDay = 3,
                CreatedAt = DateTime.UtcNow
            });
        }
        for (var index = 0; index < 100; index++)
        {
            var startTime = new TimeOnly(8 + (index % 4 * 2), 0);
            var session = new ExamSession
            {
                ExamPeriod = period,
                CourseCode = $"PERF-{index:000}",
                CourseTitle = $"Performance exam {index + 1}",
                Date = start.AddDays(index / 4),
                StartTime = startTime,
                EndTime = startTime.AddHours(2)
            };
            foreach (var room in rooms)
            {
                session.RoomSessions.Add(new RoomSession { Room = room, RequiredInvigilators = 2 });
            }
            db.ExamSessions.Add(session);
        }
        await db.SaveChangesAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var loginPage = await client.GetStringAsync("/account/login");
        var token = Regex.Match(loginPage, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        using var login = await client.PostAsync("/account/login", new FormUrlEncodedContent([
            new("Email", factory.CoordinatorEmail), new("Password", TestApplicationFactory.CoordinatorPassword),
            new("__RequestVerificationToken", token)]));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var allocationTimes = new List<long>();
        var pageTimes = new List<long>();
        for (var run = 0; run < 5; run++)
        {
            using var runScope = factory.Services.CreateScope();
            var service = new RosterAllocationService(runScope.ServiceProvider.GetRequiredService<AppDbContext>(), new IntegrationCurrentUser());
            var watch = Stopwatch.StartNew();
            var allocation = await service.GenerateAsync(false);
            watch.Stop();
            allocationTimes.Add(watch.ElapsedMilliseconds);
            Assert.True(allocation.IsSuccess, allocation.Error?.Message);
            Assert.Equal(600, allocation.Value!.Assignments.Count);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"SQL allocation took {watch.Elapsed}.");

            foreach (var route in new[] { "date", "staff", "room" })
            {
                watch.Restart();
                using var page = await client.GetAsync($"/roster/by-{route}");
                watch.Stop();
                pageTimes.Add(watch.ElapsedMilliseconds);
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Roster by {route} took {watch.Elapsed}.");
            }
        }
        output.WriteLine($"SQL generation (ms): {string.Join(", ", allocationTimes)}");
        output.WriteLine($"Roster response (date, staff, room per run, ms): {string.Join(", ", pageTimes)}");
    }
}
