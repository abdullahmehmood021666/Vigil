namespace ExamDuty.Core.Rules;

/// <summary>A readable explanation of one failed assignment rule.</summary>
/// <param name="Code">The stable code used for reporting and counting.</param>
/// <param name="Message">A plain-language explanation for the user.</param>
public sealed record RuleViolation(RuleCode Code, string Message);
