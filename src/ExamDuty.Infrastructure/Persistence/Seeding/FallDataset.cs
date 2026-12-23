using System.Security.Cryptography;
using System.Text.Json;
using ExamDuty.Core.Domain;
using ExamDuty.Core.Rules;

namespace ExamDuty.Infrastructure.Persistence.Seeding;

/// <summary>The reviewed, private combined dataset. Never used by the web upload action.</summary>
public sealed record FallDataset(
    int SchemaVersion, FallDataset.Term Period, FallDataset.Source SourceMetadata, FallDataset.Window[] SessionTimes,
    FallDataset.Block[] Buildings, FallDataset.Space[] Rooms, FallDataset.Booking[] Reservations,
    FallDataset.Degree[] Departments, FallDataset.Section[] Sections, FallDataset.Subject[] Courses,
    FallDataset.Coordinator[] Coordinators, FallDataset.Faculty[] Staff, FallDataset.Absence[] Unavailable,
    FallDataset.Sitting[] Scheduled, JsonElement[] Held, Dictionary<string, int> Expected)
{
    public const string Key = "VIGIL-F26-DEC27-V1";
    public const string Digest = "9d18fabda05fc5b1a9eb418d0d963e6499f89fbe20ec9900086d1cf753de30ab";

    public sealed record Term(string Key, string Name, DateOnly StartDate, DateOnly EndDate, string TimeZone,
        bool IsActive, bool ReserveInstructors, string InitialRoster, int InitialVersion);
    public sealed record Source(string SourceFile, string SourceSha256, string PrintedHeading,
        string FilenameClassification, string PrintedClassification, string SessionLabel);
    public sealed record Window(string Id, TimeOnly Start, TimeOnly End);
    public sealed record Block(string Code, string Name, int Floors, int FirstRoomNumber, int LastRoomNumber);
    public sealed record Space(string Code, string Building, int DisplayFloor, int Floor, string RoomType,
        int NormalCapacity, int ExamCapacity, bool IsShared, bool IsSynthetic, bool IsActive);
    public sealed record Booking(string Room, DateOnly Date, TimeOnly Start, TimeOnly End, string Kind,
        string? Department, string Purpose, bool IsSynthetic);
    public sealed record Degree(string Code, string Name, string Building, string Session);
    public sealed record Section(string Code, string Department, int Semester, int Students, string PlannedRoom);
    public sealed record Subject(string Code, string Department, string Title);
    public sealed record Coordinator(string Name, string PrimaryBlock, string Email, string Role, bool RequiresPasswordChange);
    public sealed record Faculty(string EmployeeNumber, string FullName, string Department, string Designation,
        string Email, string Role, bool RequiresPasswordChange, int MaxTotalDuties, int MaxDutiesPerDay,
        bool InvigilationEligible, bool IsActive, string Source);
    public sealed record Absence(string EmployeeNumber, DateOnly Date, string Session, TimeOnly Start, TimeOnly End, string Reason);
    public sealed record SourceCell(int Page, string Cell, DateOnly Date, bool ReviewRequired);
    public sealed record Sitting(string Id, string Department, string Section, DateOnly Date, string Session,
        TimeOnly Start, TimeOnly End, string CourseCode, string Title, string Instructor, int Students, string Room,
        SourceCell? Source, string? Resolution, int RequiredInvigilators, string ExamKey, string[] ReferenceDuty, int RoomOrder);

    public static FallDataset Read(byte[] bytes)
    {
        var data = JsonSerializer.Deserialize<FallDataset>(bytes, new JsonSerializerOptions(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true })
            ?? throw new InvalidDataException("Missing evaluation data.");
        try
        {
            data.Validate();
        }
        catch (Exception e) when (e is KeyNotFoundException or ArgumentException or NullReferenceException)
        {
            throw new InvalidDataException("Missing or invalid evaluation reference. Use the original JSON file.", e);
        }
        Check(Convert.ToHexStringLower(SHA256.HashData(bytes)) == Digest,
            "The file differs from the approved version. Reconcile it before importing.");
        return data;
    }

    private static void Check(bool valid, string row)
    {
        if (!valid)
        {
            throw new InvalidDataException($"Invalid Fall 2026 input: {row}");
        }
    }

    private static Dictionary<string, T> Index<T>(T[] items, Func<T, string> key, int expected, string name)
    {
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            Check(result.TryAdd(key(item), item), $"duplicate {name} {key(item)}");
        }
        Check(result.Count == expected, $"{name} count");
        return result;
    }

    private void Validate()
    {
        Check(SchemaVersion == 1 && Period.Key == Key && Period.TimeZone == "Asia/Karachi" &&
            Period.IsActive && Period.ReserveInstructors && Period.InitialRoster == "Draft" && Period.InitialVersion == 0 &&
            Period.StartDate == new DateOnly(2026, 12, 27) && Period.EndDate == Period.StartDate.AddDays(6) && Held.Length == 0, "period");
        var windows = Index(SessionTimes, x => x.Id, 3, "window");
        var blocks = Index(Buildings, x => x.Code, 3, "building");
        var rooms = Index(Rooms, x => x.Code, 242, "room");
        var degrees = Index(Departments, x => x.Code, 9, "degree");
        var sections = Index(Sections, x => x.Code, 44, "section");
        var courses = Index(Courses, x => $"{x.Department}/{x.Code}", 187, "course");
        var staff = Index(Staff, x => x.EmployeeNumber, 75, "employee");
        Index(Scheduled, x => x.Id, 232, "sitting");
        Check(Coordinators.Length == 3 && Coordinators.All(x => x.Role == "Coordinator" && x.RequiresPasswordChange &&
            blocks.ContainsKey(x.PrimaryBlock)) && Staff.Select(x => x.Email).Concat(Coordinators.Select(x => x.Email))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count() == 78, "accounts");
        foreach (var person in Staff)
        {
            Check(degrees.ContainsKey(person.Department) && person.Role == "Staff" && person.RequiresPasswordChange &&
                person.IsActive && person.InvigilationEligible && person.MaxTotalDuties == 8 && person.MaxDutiesPerDay == 2, person.EmployeeNumber);
        }
        foreach (var room in Rooms)
        {
            Check(blocks.ContainsKey(room.Building) && CampusRoomRules.EvaluationFloor(room.Building, room.Code) == room.Floor &&
                room.DisplayFloor == room.Floor + 1 && room.IsShared &&
                CampusRoomRules.ValidCapacity(room.NormalCapacity, room.ExamCapacity), room.Code);
        }
        bool InPeriod(DateOnly day) => day >= Period.StartDate && day <= Period.EndDate;
        var occupied = new Dictionary<string, List<TimeWindow>>();
        void Reserve(string resource, DateOnly day, TimeOnly start, TimeOnly end, string row)
        {
            Check(InPeriod(day) && start < end, row);
            var interval = new TimeWindow(day, start, end);
            var slots = occupied.TryGetValue(resource, out var list) ? list : occupied[resource] = [];
            Check(!slots.Any(interval.OverlapsWith), $"{row} overlaps {resource}");
            slots.Add(interval);
        }
        Check(Reservations.Length == 31 && Unavailable.Length == 3, "booking or absence count");
        foreach (var item in Reservations)
        {
            Check(rooms.ContainsKey(item.Room) && (item.Department is null || degrees.ContainsKey(item.Department)) &&
                Enum.TryParse<RoomReservationKind>(item.Kind, out _), item.Room);
            Reserve(item.Room, item.Date, item.Start, item.End, item.Purpose);
        }
        foreach (var item in Unavailable)
        {
            Check(staff.ContainsKey(item.EmployeeNumber), item.EmployeeNumber);
            Reserve(item.EmployeeNumber, item.Date, item.Start, item.End, item.Reason);
        }
        var teaching = Scheduled.ToLookup(x => x.Instructor, x => new TimeWindow(x.Date, x.Start, x.End));
        var crossBlock = 0;
        foreach (var x in Scheduled)
        {
            Check(windows.TryGetValue(x.Session, out var window) && window.Start == x.Start && window.End == x.End &&
                x.End - x.Start == TimeSpan.FromMinutes(150) && x.ExamKey == $"{x.Date:yyyy-MM-dd}/{x.Session}/{x.CourseCode}" &&
                sections.TryGetValue(x.Section, out var section) && section.Department == x.Department &&
                section.Students == x.Students && section.PlannedRoom == x.Room && staff.ContainsKey(x.Instructor) &&
                courses.TryGetValue($"{x.Department}/{x.CourseCode}", out var course) && course.Title == x.Title &&
                rooms.TryGetValue(x.Room, out var room) && room.IsActive && room.ExamCapacity >= x.Students &&
                x.RequiredInvigilators == CampusRoomRules.Invigilators(x.Students) && x.ReferenceDuty.Length == x.RequiredInvigilators, x.Id);
            Reserve(x.Room, x.Date, x.Start, x.End, x.Id);
            Reserve(x.Section, x.Date, x.Start, x.End, x.Id);
            foreach (var id in x.ReferenceDuty)
            {
                Check(staff.ContainsKey(id) && !teaching[id].Any(new TimeWindow(x.Date, x.Start, x.End).OverlapsWith), $"{x.Id} duty {id}");
                Reserve(id, x.Date, x.Start, x.End, x.Id);
                if (degrees[staff[id].Department].Building != rooms[x.Room].Building)
                {
                    crossBlock++;
                }
            }
        }
        var duties = Scheduled.SelectMany(x => x.ReferenceDuty.Select(id => (id, x.Date))).ToList();
        Check(duties.Count == 384 && crossBlock == 252 && duties.GroupBy(x => x.id).All(g => g.Count() <= 8) &&
            duties.GroupBy(x => x).All(g => g.Count() <= 2) && Scheduled.DistinctBy(x => x.RoomOrder).Count() == 232 &&
            Scheduled.GroupBy(x => x.ExamKey).Count() == 188 && Sections.Sum(x => x.Students) == 1404 &&
            Scheduled.Sum(x => x.Students) == 7404, "sitting or duty totals");
    }
}
