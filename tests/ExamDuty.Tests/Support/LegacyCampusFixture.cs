using System.Globalization;
using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Tests.Support;

public sealed class LegacyCampusFixture(AppDbContext db, ICurrentUser actor)
{
    public async Task<ServiceResult<int>> PrepareAsync(CancellationToken ct)
    {
        if (!actor.IsSuperAdministrator)
        {
            return ServiceResult<int>.Failure("Forbidden", "System administration access is required.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CampusService.LockAsync(db, ct);
        if (await db.Rooms.AnyAsync(item => item.IsSynthetic && item.BuildingId != null, ct))
        {
            return ServiceResult<int>.Failure("DemoExists", "The synthetic campus inventory is already present.");
        }
        var external = await db.Departments.SingleOrDefaultAsync(item => item.Code == "DEMO-EXT", ct)
            ?? new Department { Code = "DEMO-EXT", Name = "Other department (simulation)" };
        var existingCodes = (await db.Rooms.Select(item => item.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inventory = new List<Room>();
        foreach (var (code, name, max, floors) in new[] { ("E", "Engineering Block", 522, 5), ("Q", "CA Block", 322, 3), ("I", "Iqbal Block", 222, 2) })
        {
            var building = await db.Buildings.SingleOrDefaultAsync(item => item.Code == code, ct)
                ?? new Building { Code = code, Name = name, FirstRoomNumber = 101, LastRoomNumber = max };
            if (building.FirstRoomNumber != 101 || building.LastRoomNumber != max)
            {
                db.ChangeTracker.Clear();
                return ServiceResult<int>.Failure("ExistingBuilding", $"Block {code} has a different configured range. Review it before adding the demo.");
            }
            for (var floor = 0; floor < floors; floor++)
            {
                var numbers = floor % 2 == 0 ? new[] { 1, 7, 15 } : [2, 5, 20];
                for (var index = 0; index < numbers.Length; index++)
                {
                    var roomCode = code + ((floor + 1) * 100 + numbers[index]).ToString(CultureInfo.InvariantCulture);
                    if (!existingCodes.Add(roomCode))
                    {
                        continue;
                    }
                    inventory.Add(new Room
                    {
                        Name = roomCode,
                        Building = building,
                        Floor = floor,
                        Location = name,
                        RoomType = index == 2 ? "Seminar room" : "Classroom",
                        NormalCapacity = index == 0 ? 72 : 60,
                        ExamCapacity = index == 0 ? 36 : 32,
                        IsShared = !(code == "Q" && floor == 2 && index == 2),
                        Department = code == "Q" && floor == 2 && index == 2 ? external : null,
                        IsSynthetic = true,
                        IsActive = !(code == "I" && floor == 1 && index == 2)
                    });
                }
            }
        }
        if (inventory.Count < 8)
        {
            db.ChangeTracker.Clear();
            return ServiceResult<int>.Failure("ExistingRooms", "The configured inventory already uses most demonstration room codes.");
        }
        db.Rooms.AddRange(inventory);
        var days = new[] { 26, 28, 29, 30, 31 }.Select(day => new DateOnly(2026, 12, day))
            .Concat([new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 2)]).ToArray();
        for (var i = 0; i < days.Length; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                db.RoomReservations.Add(new RoomReservation
                {
                    Room = inventory[(i * 3 + j) % Math.Min(inventory.Count, 20)],
                    Department = j == 0 ? external : null,
                    Date = days[i],
                    StartTime = new TimeOnly(15, 0),
                    EndTime = new TimeOnly(18, 0),
                    Kind = (RoomReservationKind)j,
                    Purpose = j switch
                    {
                        0 => "Other department examination",
                        1 => "Teaching activity",
                        2 => "Maintenance",
                        _ => "Temporary closure"
                    },
                    IsSynthetic = true
                });
            }
        }
        for (var index = 1; index <= 24; index++)
        {
            var id = "DEMO-CAMPUS-" + index.ToString("00", CultureInfo.InvariantCulture);
            if (!await db.Staff.AnyAsync(item => item.EmployeeNumber == id, ct))
            {
                var person = new Staff
                {
                    FullName = "Demo Invigilator " + index.ToString("00", CultureInfo.InvariantCulture),
                    EmployeeNumber = id,
                    MaxTotalDuties = 7,
                    MaxDutiesPerDay = 1,
                    CreatedAt = DateTime.UtcNow,
                    AcademicSourceNote = "Synthetic demonstration staff."
                };
                person.UnavailablePeriods.Add(new UnavailablePeriod
                {
                    Date = days[(index - 1) % days.Length],
                    StartTime = new TimeOnly(15, 15),
                    EndTime = new TimeOnly(17, 45),
                    Reason = "Synthetic availability example"
                });
                db.Staff.Add(person);
            }
        }
        db.AuditLogs.Add(new AuditLog
        {
            Timestamp = DateTime.UtcNow,
            UserId = actor.Id,
            UserName = actor.Name,
            Action = AuditAction.CampusChanged,
            EntityType = nameof(Building),
            Summary = "Created test inventory."
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<int>.Success(inventory.Count);
    }
}
