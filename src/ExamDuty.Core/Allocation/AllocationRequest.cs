using ExamDuty.Core.Rules;

namespace ExamDuty.Core.Allocation;

/// <summary>Inputs needed to create an allocation without database access.</summary>
/// <param name="Staff">Staff members considered for assignment.</param>
/// <param name="Slots">Room sessions and their required staffing levels.</param>
/// <param name="ExistingAssignments">Assignments that may be kept.</param>
/// <param name="KeepExisting">Whether current assignments seed the allocation.</param>
public sealed record AllocationRequest(
    IReadOnlyList<StaffProfile> Staff,
    IReadOnlyList<DutySlot> Slots,
    IReadOnlyList<AssignedDuty> ExistingAssignments,
    bool KeepExisting);
