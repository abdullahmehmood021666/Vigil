using ExamDuty.Core.Common;
using ExamDuty.Core.Rules;

namespace ExamDuty.Core.Abstractions;

/// <summary>Checks candidates and changes one assignment in the active draft.</summary>
public interface IReplacementService
{
    Task<ServiceResult<ReplacementOptions>> GetCandidatesAsync(int assignmentId, CancellationToken cancellationToken);
    Task<ServiceResult<string>> ReplaceAsync(int assignmentId, int staffId, CancellationToken cancellationToken);
}

public sealed record ReplacementOptions(int AssignmentId, string Course, string Room, string CurrentStaff, IReadOnlyList<ReplacementCandidate> Candidates,
    string? CourseTitle = null, DateOnly Date = default, TimeOnly Start = default, TimeOnly End = default);

public sealed record ReplacementCandidate(int StaffId, string Name, decimal Hours, IReadOnlyList<RuleViolation> Violations, string? EmployeeNumber = null, int? DepartmentId = null);
