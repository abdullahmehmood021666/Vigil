using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

public sealed record GridWindow(string Name, TimeOnly Start, TimeOnly End);
public sealed record GridTile(Room Room, string Status, string Reason, TimeOnly Start, TimeOnly End, int? ReservationId = null, IReadOnlyList<GridExam>? Exams = null);
public sealed record GridExam(int Id, string Code, string Title, TimeOnly Start, TimeOnly End, int? Students, int Required, string[] Sections);
public sealed record RoomGrid(Building[] Blocks, Building Block, int[] Floors, int Floor, DateOnly Day,
    DateOnly First, DateOnly Last, GridWindow[] Windows, GridWindow Window, GridTile[] Tiles, bool HasRooms);

public sealed class CampusAvailability(AppDbContext db, ICurrentUser actor)
{
    private static readonly GridWindow[] _evaluationWindows =
    [
        new("I", new(8, 30), new(11, 0)),
        new("II", new(11, 30), new(14, 0)),
        new("III", new(15, 15), new(17, 45))
    ];

    public async Task<RoomGrid?> ReadAsync(string? block, int? level, DateOnly? day, string? session, CancellationToken ct, bool forExamOperations = false)
    {
        if (forExamOperations ? !actor.CanManageExams : !actor.IsSuperAdministrator)
        {
            return null;
        }
        var period = await db.ExamPeriods.AsNoTracking().SingleOrDefaultAsync(x => x.IsActive, ct);
        var buildings = await db.Buildings.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct);
        if (period is null || buildings.Count == 0)
        {
            return null;
        }
        var blocks = buildings.OrderBy(x => x.Code switch { "L" => 0, "Q" => 1, "I" => 2, _ => 3 }).ToArray();
        var selected = blocks.FirstOrDefault(x => string.Equals(x.Code, block, StringComparison.OrdinalIgnoreCase)) ?? blocks[0];
        var offset = CampusService.DisplayFloor(selected, 0, await CampusService.IsEvaluationAsync(db, ct));
        var floorQuery = db.Rooms.AsNoTracking().Where(x => x.BuildingId == selected.Id && x.Floor != null);
        var firstFloor = selected.FirstRoomNumber / 100;
        var lastFloor = selected.LastRoomNumber / 100;
        var floors = Enumerable.Range(firstFloor - 1 + offset, lastFloor - firstFloor + 1).ToArray();
        var floor = level.HasValue && floors.Contains(level.Value) ? level.Value : floors[0];
        var date = day.HasValue && day >= period.StartDate && day <= period.EndDate ? day.Value : period.StartDate;
        var windows = _evaluationWindows;
        if (!await db.TimetableImports.AnyAsync(x => x.ExamPeriodId == period.Id && x.Fingerprint == Persistence.Seeding.FallDataset.Digest, ct))
        {
            var intervals = await db.ExamSessions.Where(x => x.ExamPeriodId == period.Id)
                .Select(x => new { x.StartTime, x.EndTime }).Distinct().OrderBy(x => x.StartTime).ThenBy(x => x.EndTime).ToListAsync(ct);
            if (intervals.Count > 0)
            {
                windows = intervals.Select((x, i) => new GridWindow($"{i + 1}", x.StartTime, x.EndTime)).ToArray();
            }
        }
        var window = windows.FirstOrDefault(x => x.Name == session) ?? windows[0];
        var rooms = await floorQuery.Where(x => x.Floor == floor - offset).OrderBy(x => x.Name).ToArrayAsync(ct);
        var ids = rooms.Select(x => x.Id).ToArray();
        var reservations = await db.RoomReservations.AsNoTracking().Where(x => ids.Contains(x.RoomId) && x.Date == date &&
            x.StartTime < window.End && window.Start < x.EndTime)
            .OrderByDescending(x => x.Kind == RoomReservationKind.TemporaryClosure)
            .ThenByDescending(x => x.Kind == RoomReservationKind.Maintenance).ThenBy(x => x.StartTime).ToListAsync(ct);
        var exams = await db.RoomSessions.AsNoTracking().Where(x => ids.Contains(x.RoomId) && x.ExamSession.Date == date &&
            x.ExamSession.StartTime < window.End && window.Start < x.ExamSession.EndTime)
            .OrderBy(x => x.ExamSession.StartTime)
            .Select(x => new
            {
                x.RoomId,
                Exam = new GridExam(x.ExamSessionId, x.ExamSession.CourseCode, x.ExamSession.CourseTitle,
                x.ExamSession.StartTime, x.ExamSession.EndTime, x.ExamSession.Students, x.RequiredInvigilators,
                x.ExamSession.Offerings.Select(a => a.CourseOffering.Section.Code).OrderBy(code => code).ToArray())
            })
            .ToListAsync(ct);
        var byRoom = exams.ToLookup(x => x.RoomId, x => x.Exam);

        GridTile Tile(Room room)
        {
            if (!room.IsActive)
            {
                return new(room, "Closed", "Room inactive", window.Start, window.End);
            }
            if (reservations.FirstOrDefault(x => x.RoomId == room.Id) is { } booking)
            {
                var status = booking.Kind switch
                {
                    RoomReservationKind.TemporaryClosure => "Closed",
                    RoomReservationKind.Maintenance => "Maintenance",
                    _ => "Booked"
                };
                return new(room, status, booking.Purpose, booking.StartTime, booking.EndTime, booking.Id);
            }
            return byRoom[room.Id].FirstOrDefault() is { } exam
                ? new(room, "Booked", exam.Title, exam.Start, exam.End, Exams: byRoom[room.Id].ToArray())
                : new(room, "Available", "No overlapping bookings", window.Start, window.End);
        }
        return new(blocks, selected, floors, floor, date, period.StartDate, period.EndDate, windows, window, rooms.Select(Tile).ToArray(),
            rooms.Length > 0 || await floorQuery.AnyAsync(ct));
    }
}
