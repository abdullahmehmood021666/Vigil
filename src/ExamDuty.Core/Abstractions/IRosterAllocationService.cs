using ExamDuty.Core.Allocation;
using ExamDuty.Core.Common;

namespace ExamDuty.Core.Abstractions;

/// <summary>Generates or previews the active period's draft roster.</summary>
public interface IRosterAllocationService
{
    Task<ServiceResult<int>> ResetAsync(int rosterId, int version, int assignmentCount, CancellationToken ct);

    Task<ServiceResult<AllocationResult>> GenerateAsync(
        bool keepExisting,
        CancellationToken cancellationToken = default);
}
