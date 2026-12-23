namespace ExamDuty.Core.Rules;

/// <summary>The outcome of checking a possible assignment.</summary>
public sealed class ValidationResult
{
    /// <summary>Creates a result from the rule violations found.</summary>
    /// <param name="violations">All rules the assignment failed.</param>
    public ValidationResult(IEnumerable<RuleViolation> violations)
    {
        ArgumentNullException.ThrowIfNull(violations);
        Violations = Array.AsReadOnly(violations.ToArray());
    }

    /// <summary>Gets whether the assignment passed every rule.</summary>
    public bool IsValid => Violations.Count == 0;

    /// <summary>Gets all rule violations in a stable order.</summary>
    public IReadOnlyList<RuleViolation> Violations { get; }
}
