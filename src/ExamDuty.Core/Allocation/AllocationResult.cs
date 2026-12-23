using ExamDuty.Core.Rules;

namespace ExamDuty.Core.Allocation;

/// <summary>The assignments, vacancies, and workloads produced by allocation.</summary>
/// <param name="Assignments">All retained and newly generated duties.</param>
/// <param name="Vacancies">Required places that could not be filled.</param>
/// <param name="Workloads">Duty counts and hours for each staff member.</param>
public sealed record AllocationResult(
    IReadOnlyList<AssignedDuty> Assignments,
    IReadOnlyList<Vacancy> Vacancies,
    IReadOnlyList<StaffWorkload> Workloads);

/// <summary>A room session with one or more unfilled invigilator places.</summary>
/// <param name="Slot">The room session that still needs staff.</param>
/// <param name="Missing">The number of unfilled places.</param>
/// <param name="RejectionCounts">How many candidates failed each rule.</param>
public sealed record Vacancy(
    DutySlot Slot,
    int Missing,
    IReadOnlyDictionary<RuleCode, int> RejectionCounts);

/// <summary>A staff member's assigned duty count and total exam hours.</summary>
/// <param name="StaffId">The staff identifier.</param>
/// <param name="DutyCount">The number of assigned duties.</param>
/// <param name="TotalHours">The sum of assigned exam durations.</param>
public sealed record StaffWorkload(int StaffId, int DutyCount, decimal TotalHours);
