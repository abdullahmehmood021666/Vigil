using System.Diagnostics;
using ExamDuty.Core.Allocation;
using ExamDuty.Core.Rules;
using Xunit;
using Xunit.Abstractions;

namespace ExamDuty.Tests.Unit.Allocation;

public sealed class AllocatorTests
{
    private static readonly DateOnly _examDate = new(2026, 1, 12);
    private Allocator Allocator => new(new RuleValidator());
    private readonly ITestOutputHelper _output;

    public AllocatorTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    [Trait("Req", "FR-06")]
    public void VS01_CompleteRoster_FillsEveryRoomSession()
    {
        var request = Request(
            [Staff(1), Staff(2)],
            [Slot(10, "09:00", "10:00"), Slot(20, "11:00", "12:00")]);

        var result = Allocator.Generate(request);

        Assert.Equal(2, result.Assignments.Count);
        Assert.Empty(result.Vacancies);
    }

    [Fact]
    [Trait("Req", "FR-07")]
    public void VS02_PartiallyOverlappingSessions_NeverSameStaff()
    {
        var request = Request(
            [Staff(1), Staff(2)],
            [Slot(10, "09:00", "11:00"), Slot(20, "10:00", "12:00")]);

        var result = Allocator.Generate(request);

        Assert.Equal(2, result.Assignments.Count);
        Assert.NotEqual(result.Assignments[0].StaffId, result.Assignments[1].StaffId);
        Assert.Empty(result.Vacancies);
    }

    [Fact]
    [Trait("Req", "VS-03")]
    public void VS03_UnavailableStaff_NotAssigned()
    {
        var unavailable = Staff(1, unavailable: [Window("09:00", "12:00")]);
        var request = Request([unavailable, Staff(2)], [Slot(10)]);

        var result = Allocator.Generate(request);

        Assert.DoesNotContain(result.Assignments, duty => duty.StaffId == unavailable.Id);
        Assert.Contains(result.Assignments, duty => duty.StaffId == 2);
    }

    [Fact]
    [Trait("Req", "VS-04")]
    public void VS04_StaffShortage_ReportsVacanciesWithReasons()
    {
        var request = Request(
            [Staff(1, maxTotal: 0), Staff(2, isActive: false)],
            [Slot(10, required: 1)]);

        var result = Allocator.Generate(request);

        var vacancy = Assert.Single(result.Vacancies);
        Assert.Equal(1, vacancy.Missing);
        Assert.Equal(1, vacancy.RejectionCounts[RuleCode.MaxTotalDuties]);
        Assert.Equal(1, vacancy.RejectionCounts[RuleCode.Inactive]);
        Assert.Equal(1, result.Assignments.Count + result.Vacancies.Sum(item => item.Missing));
    }

    [Fact]
    [Trait("Req", "VS-05")]
    public void VS05_MaxDutyLimit_NeverExceeded()
    {
        var request = Request(
            [Staff(1, maxTotal: 1)],
            [Slot(10, "08:00", "09:00"), Slot(20, "10:00", "11:00")]);

        var result = Allocator.Generate(request);

        Assert.Single(result.Assignments);
        Assert.Single(result.Vacancies);
        Assert.Equal(1, result.Workloads.Single(workload => workload.StaffId == 1).DutyCount);
    }

    [Fact]
    [Trait("Req", "VS-06")]
    public void VS06_WorkloadTotals_MatchAssignments()
    {
        var request = Request(
            [Staff(1), Staff(2)],
            [Slot(10, "08:00", "10:00"), Slot(20, "11:00", "12:00")]);

        var result = Allocator.Generate(request);

        foreach (var workload in result.Workloads)
        {
            var duties = result.Assignments.Where(assignment => assignment.StaffId == workload.StaffId).ToArray();
            Assert.Equal(duties.Length, workload.DutyCount);
            Assert.Equal(duties.Sum(duty => Hours(duty.Window)), workload.TotalHours);
        }
    }

    [Fact]
    [Trait("Req", "FR-07")]
    public void Generate_WithAmpleStaff_KeepsWorkloadsWithinOneSession()
    {
        var slots = Enumerable.Range(1, 8)
            .Select(index => Slot(index, "09:00", "10:00"))
            .ToArray();
        var request = Request(Enumerable.Range(1, 4).Select(id => Staff(id)).ToArray(), slots);

        var result = Allocator.Generate(request);

        var workloads = result.Workloads.Select(workload => workload.TotalHours).ToArray();
        Assert.True(workloads.Max() - workloads.Min() <= 1m);
    }

    [Fact]
    [Trait("Req", "FR-07")]
    public void Generate_SameInput_IsDeterministic()
    {
        var request = Request(
            [Staff(3), Staff(1), Staff(2)],
            [Slot(30), Slot(10), Slot(20)]);

        var first = Allocator.Generate(request);
        var second = Allocator.Generate(request);

        Assert.Equal(first.Assignments, second.Assignments);
        Assert.Equal(first.Vacancies, second.Vacancies);
        Assert.Equal(first.Workloads, second.Workloads);
    }

    [Fact]
    [Trait("Req", "FR-07")]
    public void Generate_PrioritizesSlotWithFewerEligibleStaff()
    {
        var restrictedSlot = Slot(10, "09:00", "10:00");
        var openSlot = Slot(20, "11:00", "12:00");
        var onlyRestrictedStaff = Staff(1, maxTotal: 1);
        var otherStaff = Staff(2, unavailable: [restrictedSlot.Window]);
        var request = Request([onlyRestrictedStaff, otherStaff], [openSlot, restrictedSlot]);

        var result = Allocator.Generate(request);

        Assert.Contains(result.Assignments, duty => duty.RoomSessionId == restrictedSlot.RoomSessionId && duty.StaffId == 1);
        Assert.Contains(result.Assignments, duty => duty.RoomSessionId == openSlot.RoomSessionId && duty.StaffId == 2);
        Assert.Empty(result.Vacancies);
    }

    [Fact]
    [Trait("Req", "FR-06")]
    public void Generate_KeepExistingFalse_DiscardsExistingAssignments()
    {
        var oldDuty = Duty(1, 10, "08:00", "09:00");
        var request = Request([Staff(1), Staff(2)], [Slot(20)], [oldDuty], keepExisting: false);

        var result = Allocator.Generate(request);

        Assert.DoesNotContain(result.Assignments, duty => duty.RoomSessionId == oldDuty.RoomSessionId);
    }

    [Fact]
    [Trait("Req", "FR-06")]
    public void Generate_KeepExistingTrue_PreservesAssignmentAndCountsItsWorkload()
    {
        var existing = Duty(1, 10, "08:00", "09:00");
        var request = Request(
            [Staff(1), Staff(2)],
            [Slot(10, "08:00", "09:00"), Slot(20, "11:00", "12:00")],
            [existing],
            keepExisting: true);

        var result = Allocator.Generate(request);

        Assert.Contains(existing, result.Assignments);
        Assert.Equal(2, result.Assignments.Count);
        Assert.Equal(1m, result.Workloads.Single(workload => workload.StaffId == 1).TotalHours);
    }

    [Fact]
    [Trait("Req", "FR-07")]
    public void Generate_ResultAssignments_PassRules()
    {
        var staff = new[]
        {
            Staff(1, maxTotal: 2, maxPerDay: 1),
            Staff(2, maxTotal: 2, maxPerDay: 1),
            Staff(3, maxTotal: 2, maxPerDay: 1)
        };
        var request = Request(
            staff,
            [Slot(10, "09:00", "11:00"), Slot(20, "10:00", "12:00"), Slot(30, "11:00", "13:00")]);

        var result = Allocator.Generate(request);

        foreach (var staffProfile in staff)
        {
            var duties = result.Assignments.Where(assignment => assignment.StaffId == staffProfile.Id).ToArray();
            for (var index = 0; index < duties.Length; index++)
            {
                var target = request.Slots.Single(slot => slot.RoomSessionId == duties[index].RoomSessionId);
                var otherDuties = duties.Where((_, dutyIndex) => dutyIndex != index).ToArray();
                Assert.True(new RuleValidator().Validate(staffProfile, target, otherDuties).IsValid);
            }
        }

        Assert.Equal(
            request.Slots.Sum(slot => slot.Required),
            result.Assignments.Count + result.Vacancies.Sum(vacancy => vacancy.Missing));
    }

    [Fact]
    [Trait("Req", "NFR-06")]
    public void Generate_PerformanceDataset_CompletesWithinFiveSeconds()
    {
        const int staffCount = 60;
        const int sessionCount = 100;
        const int roomSessionCount = 300;
        var staff = Enumerable.Range(1, staffCount)
            .Select(id => Staff(id, maxTotal: 12, maxPerDay: 2))
            .ToArray();
        var slots = Enumerable.Range(0, roomSessionCount)
            .Select(index =>
            {
                var session = index / 3;
                var date = _examDate.AddDays(session / 5);
                var start = TimeOnly.FromTimeSpan(TimeSpan.FromHours(7) + TimeSpan.FromHours(2 * (session % 5)));
                var window = new TimeWindow(date, start, start.AddHours(2));
                return new DutySlot(index + 1, session + 1, window, 2);
            })
            .ToArray();
        var request = Request(staff, slots);
        var stopwatch = Stopwatch.StartNew();

        var result = Allocator.Generate(request);

        stopwatch.Stop();
        _output.WriteLine($"60 staff, 100 sessions, 300 room sessions, 600 duties: {stopwatch.ElapsedMilliseconds} ms");
        Assert.Equal(sessionCount, slots.Select(slot => slot.SessionId).Distinct().Count());
        Assert.Equal(600, result.Assignments.Count);
        Assert.Empty(result.Vacancies);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Allocation took {stopwatch.Elapsed}.");
    }

    private static AllocationRequest Request(
        IReadOnlyList<StaffProfile> staff,
        IReadOnlyList<DutySlot> slots,
        IReadOnlyList<AssignedDuty>? existing = null,
        bool keepExisting = false) =>
        new(staff, slots, existing ?? [], keepExisting);

    private static StaffProfile Staff(
        int id,
        int maxTotal = 5,
        int? maxPerDay = null,
        bool isActive = true,
        IReadOnlyList<TimeWindow>? unavailable = null) =>
        new(id, $"Teacher {id}", maxTotal, maxPerDay, isActive, unavailable ?? []);

    private static DutySlot Slot(int roomSessionId, string start = "09:00", string end = "10:00", int required = 1) =>
        new(roomSessionId, roomSessionId, Window(start, end), required);

    private static AssignedDuty Duty(int staffId, int roomSessionId, string start, string end) =>
        new(staffId, roomSessionId, roomSessionId, Window(start, end));

    private static TimeWindow Window(string start, string end) =>
        new(_examDate, TimeOnly.Parse(start), TimeOnly.Parse(end));

    private static decimal Hours(TimeWindow window) =>
        (decimal)(window.End - window.Start).TotalHours;
}
