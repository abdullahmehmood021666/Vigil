namespace ExamDuty.Core.Rules;

/// <summary>Identifies a rule that prevents a staff assignment.</summary>
public enum RuleCode
{
    Overlap,
    Unavailable,
    MaxTotalDuties,
    MaxDutiesPerDay,
    Inactive,
    AlreadyInRoom
}
