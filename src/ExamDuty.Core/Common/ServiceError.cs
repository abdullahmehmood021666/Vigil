namespace ExamDuty.Core.Common;

/// <summary>An expected failure returned by a service operation.</summary>
public sealed record ServiceError(string Code, string Message);
