using ExamDuty.Core.Rules;
using Xunit;

namespace ExamDuty.Tests.Unit.Rules;

public sealed class RuleValidatorTests
{
    private static readonly DateOnly _examDate = new(2026, 1, 12);
    private RuleValidator Validator => new();

    [Fact]
    [Trait("Req", "BR-01")]
    public void Validate_AdjacentDuty_IsAllowed()
    {
        var staff = Profile();
        var duties = new[] { Duty(1, "09:00", "10:00") };

        var result = Validator.Validate(staff, Slot(2, "10:00", "11:00"), duties);

        Assert.True(result.IsValid);
        Assert.Empty(result.Violations);
    }

    [Theory]
    [InlineData("09:00", "11:00", "09:00", "11:00")]
    [InlineData("09:00", "12:00", "10:00", "11:00")]
    [InlineData("09:00", "11:00", "10:00", "12:00")]
    [Trait("Req", "BR-01")]
    public void Validate_OverlappingDuty_IsRejected(
        string existingStart,
        string existingEnd,
        string targetStart,
        string targetEnd)
    {
        var result = Validator.Validate(
            Profile(),
            Slot(2, targetStart, targetEnd),
            new[] { Duty(1, existingStart, existingEnd) });

        Assert.Contains(result.Violations, violation => violation.Code == RuleCode.Overlap);
    }

    [Fact]
    [Trait("Req", "BR-02")]
    public void Validate_PartiallyUnavailable_IsRejected()
    {
        var staff = Profile(unavailable: [Window("09:30", "10:30")]);

        var result = Validator.Validate(staff, Slot(2, "10:00", "11:00"), []);

        Assert.Contains(result.Violations, violation => violation.Code == RuleCode.Unavailable);
    }

    [Fact]
    [Trait("Req", "BR-02")]
    public void Validate_AdjacentUnavailableWindow_IsAllowed()
    {
        var staff = Profile(unavailable: [Window("09:00", "10:00")]);

        var result = Validator.Validate(staff, Slot(2, "10:00", "11:00"), []);

        Assert.True(result.IsValid);
    }

    [Fact]
    [Trait("Req", "BR-03")]
    public void Validate_AtLimitMinusOne_IsAllowed()
    {
        var staff = Profile(maxTotal: 2);

        var result = Validator.Validate(staff, Slot(2), [Duty(1, "08:00", "09:00")]);

        Assert.True(result.IsValid);
    }

    [Fact]
    [Trait("Req", "BR-03")]
    public void Validate_AtTotalLimit_IsRejected()
    {
        var staff = Profile(maxTotal: 2);

        var result = Validator.Validate(staff, Slot(3), [Duty(1), Duty(2)]);

        Assert.Contains(result.Violations, violation => violation.Code == RuleCode.MaxTotalDuties);
    }

    [Fact]
    [Trait("Req", "BR-03")]
    public void Validate_ZeroTotalLimit_IsRejected()
    {
        var result = Validator.Validate(Profile(maxTotal: 0), Slot(), []);

        Assert.Contains(result.Violations, violation => violation.Code == RuleCode.MaxTotalDuties);
    }

    [Fact]
    [Trait("Req", "BR-03")]
    public void Validate_DailyLimitOnlyCountsDutiesOnTargetDate()
    {
        var staff = Profile(maxPerDay: 1);
        var otherDate = Duty(1) with { Window = Window("09:00", "10:00") with { Date = _examDate.AddDays(1) } };

        var result = Validator.Validate(staff, Slot(2), [otherDate]);

        Assert.True(result.IsValid);
    }

    [Fact]
    [Trait("Req", "BR-03")]
    public void Validate_AtDailyLimit_IsRejected()
    {
        var result = Validator.Validate(
            Profile(maxPerDay: 1),
            Slot(2),
            [Duty(1, "08:00", "09:00")]);

        Assert.Contains(result.Violations, violation => violation.Code == RuleCode.MaxDutiesPerDay);
    }

    [Fact]
    [Trait("Req", "BR-04")]
    public void Validate_InactiveStaff_IsRejected()
    {
        var result = Validator.Validate(Profile(isActive: false), Slot(), []);

        Assert.Contains(result.Violations, violation => violation.Code == RuleCode.Inactive);
    }

    [Fact]
    [Trait("Req", "BR-05")]
    public void Validate_SameRoomSession_IsRejected()
    {
        var result = Validator.Validate(Profile(), Slot(roomSessionId: 1), [Duty(1)]);

        Assert.Contains(result.Violations, violation => violation.Code == RuleCode.AlreadyInRoom);
        Assert.DoesNotContain(result.Violations, violation => violation.Code == RuleCode.Overlap);
    }

    [Fact]
    [Trait("Req", "BR-01")]
    public void Validate_ReturnsEveryApplicableViolation()
    {
        var staff = Profile(maxTotal: 1, maxPerDay: 1, isActive: false, unavailable: [Window()]);

        var result = Validator.Validate(staff, Slot(1), [Duty(1), Duty(3)]);

        Assert.Equal(
            [RuleCode.AlreadyInRoom, RuleCode.Unavailable, RuleCode.Overlap,
                RuleCode.MaxTotalDuties, RuleCode.MaxDutiesPerDay, RuleCode.Inactive],
            result.Violations.Select(violation => violation.Code));
    }

    private static StaffProfile Profile(
        int maxTotal = 5,
        int? maxPerDay = null,
        bool isActive = true,
        IReadOnlyList<TimeWindow>? unavailable = null) =>
        new(1, "Teacher One", maxTotal, maxPerDay, isActive, unavailable ?? []);

    private static DutySlot Slot(int roomSessionId = 2, string start = "10:00", string end = "11:00") =>
        new(roomSessionId, roomSessionId, Window(start, end), 1);

    private static AssignedDuty Duty(int roomSessionId, string start = "10:00", string end = "11:00") =>
        new(1, roomSessionId, roomSessionId, Window(start, end));

    private static TimeWindow Window(string start = "10:00", string end = "11:00") =>
        new(_examDate, TimeOnly.Parse(start), TimeOnly.Parse(end));
}
