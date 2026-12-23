using ExamDuty.Core.Common;

namespace ExamDuty.Core.Abstractions;

/// <summary>Coordinates permission-checked staff management.</summary>
public interface IStaffService
{
    Task<PagedResult<StaffListItem>> ListAsync(
        string? search,
        int page,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<StaffListItem>> GetAsync(int id, CancellationToken cancellationToken = default);

    Task<ServiceResult<StaffListItem>> CreateAsync(StaffInput input, CancellationToken cancellationToken = default);

    Task<ServiceResult<StaffListItem>> UpdateAsync(
        int id,
        StaffInput input,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<bool>> DeactivateAsync(int id, CancellationToken cancellationToken = default);

    Task<ServiceResult<IReadOnlyList<UnavailabilityItem>>> ListUnavailabilityAsync(
        int staffId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<UnavailabilityItem>> AddUnavailabilityAsync(
        int staffId,
        UnavailabilityInput input,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<bool>> RemoveUnavailabilityAsync(
        int staffId,
        int unavailabilityId,
        CancellationToken cancellationToken = default);
}
