namespace ExamDuty.Core.Rules;

/// <summary>Checks whether a staff member can take a duty slot.</summary>
public sealed class RuleValidator
{
    /// <summary>Returns every rule violation for assigning the staff member to the slot.</summary>
    /// <param name="staff">The staff member and their restrictions.</param>
    /// <param name="target">The room session to assign.</param>
    /// <param name="staffDuties">The staff member's current duties.</param>
    /// <returns>A result containing all applicable violations.</returns>
    public ValidationResult Validate(
        StaffProfile staff,
        DutySlot target,
        IReadOnlyCollection<AssignedDuty> staffDuties)
    {
        ArgumentNullException.ThrowIfNull(staff);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(staffDuties);

        var violations = new List<RuleViolation>();

        if (staffDuties.Any(duty => duty.RoomSessionId == target.RoomSessionId))
        {
            violations.Add(new RuleViolation(
                RuleCode.AlreadyInRoom,
                "Already assigned to this room session."));
        }

        if (staff.Unavailable.Any(window => window.OverlapsWith(target.Window)))
        {
            violations.Add(new RuleViolation(
                RuleCode.Unavailable,
                "The staff member is unavailable during this exam."));
        }

        if (staffDuties.Any(duty =>
            duty.RoomSessionId != target.RoomSessionId && duty.Window.OverlapsWith(target.Window)))
        {
            violations.Add(new RuleViolation(
                RuleCode.Overlap,
                "This exam overlaps with another assigned duty."));
        }

        if (staffDuties.Count >= staff.MaxTotalDuties)
        {
            violations.Add(new RuleViolation(
                RuleCode.MaxTotalDuties,
                $"Already at the limit of {staff.MaxTotalDuties} duties."));
        }

        if (staff.MaxDutiesPerDay is int dailyLimit &&
            staffDuties.Count(duty => duty.Window.Date == target.Window.Date) >= dailyLimit)
        {
            violations.Add(new RuleViolation(
                RuleCode.MaxDutiesPerDay,
                $"Already at the limit of {dailyLimit} duties on this day."));
        }

        if (!staff.IsActive)
        {
            violations.Add(new RuleViolation(RuleCode.Inactive, "Staff member is inactive."));
        }

        return new ValidationResult(violations);
    }
}
