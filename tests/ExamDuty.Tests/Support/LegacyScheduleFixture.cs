using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;

namespace ExamDuty.Tests.Support;

internal sealed class LegacyScheduleFixture(AppDbContext context, UserManager<ApplicationUser> userManager,
    TestApplicationFactory factory)
{
    internal async Task SeedAsync()
    {
        await EnsureCoordinatorAsync();
        AddDemoSchedule();
        await context.SaveChangesAsync();
    }

    private async Task EnsureCoordinatorAsync()
    {
        var coordinator = await userManager.FindByEmailAsync(factory.CoordinatorEmail);
        if (coordinator is null)
        {
            coordinator = new ApplicationUser
            {
                UserName = factory.CoordinatorEmail,
                Email = factory.CoordinatorEmail,
                FullName = "Vigil Coordinator",
                EmailConfirmed = true
            };
            var result = await userManager.CreateAsync(coordinator, TestApplicationFactory.CoordinatorPassword);
            EnsureIdentityResultSucceeded(result, "Could not create the demo coordinator account");
            EnsureIdentityResultSucceeded(await userManager.AddToRoleAsync(coordinator, RoleNames.Coordinator), "Could not add the coordinator role to the demo account");
        }
    }

    private void AddDemoSchedule()
    {
        var period = new ExamPeriod
        {
            Name = "Fall 2026 Examination Period",
            StartDate = new DateOnly(2026, 12, 1),
            EndDate = new DateOnly(2026, 12, 5),
            IsActive = true
        };

        for (var index = 1; index <= 10; index++)
        {
            context.Staff.Add(new Staff
            {
                FullName = $"Demo Staff {index:00}",
                EmployeeNumber = $"DEMO-{index:000}",
                Email = $"staff{index:00}@vigil.local",
                Designation = index % 2 == 0 ? "Lecturer" : "Assistant Professor",
                MaxTotalDuties = 6,
                MaxDutiesPerDay = 2,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
        }

        var rooms = Enumerable.Range(1, 6)
            .Select(index => new Room { Name = $"Room {index}", Location = "Main Building", IsActive = true })
            .ToArray();
        context.Rooms.AddRange(rooms);

        var sessionDetails = new[]
        {
            ("SEN-311", "Software Construction", 1, 9, 0, 11, 0),
            ("MAT-201", "Discrete Mathematics", 1, 10, 0, 12, 0),
            ("DBS-210", "Database Systems", 2, 9, 0, 11, 0),
            ("NET-220", "Computer Networks", 2, 11, 0, 13, 0),
            ("SWE-301", "Software Engineering", 3, 9, 0, 11, 0),
            ("SEC-310", "Information Security", 3, 11, 0, 13, 0)
        };

        foreach (var (courseCode, title, day, startHour, startMinute, endHour, endMinute) in sessionDetails)
        {
            var session = new ExamSession
            {
                ExamPeriod = period,
                CourseCode = courseCode,
                CourseTitle = title,
                Date = new DateOnly(2026, 12, day),
                StartTime = new TimeOnly(startHour, startMinute),
                EndTime = new TimeOnly(endHour, endMinute)
            };

            var roomCount = courseCode == "MAT-201" ? 4 : 2;
            for (var roomIndex = 0; roomIndex < roomCount; roomIndex++)
            {
                session.RoomSessions.Add(new RoomSession
                {
                    Room = rooms[courseCode == "MAT-201" ? roomIndex + 2 : roomIndex],
                    RequiredInvigilators = courseCode == "SEC-310" ? (roomIndex == 0 ? 10 : 2) : (roomIndex == 0 ? 2 : 1)
                });
            }

            period.Sessions.Add(session);
        }

        context.ExamPeriods.Add(period);
        context.Rosters.Add(new Roster
        {
            ExamPeriod = period,
            Name = "Fall 2026 Draft",
            Status = RosterStatus.Draft,
            CurrentVersion = 0,
            CreatedAt = DateTime.UtcNow
        });
    }

    private static void EnsureIdentityResultSucceeded(IdentityResult result, string message)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(error => error.Description));
            throw new InvalidOperationException($"{message}: {errors}");
        }
    }
}
