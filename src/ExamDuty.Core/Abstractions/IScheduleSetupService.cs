using ExamDuty.Core.Common;

namespace ExamDuty.Core.Abstractions;

/// <summary>Maintains the active exam period and its schedule inputs.</summary>
public interface IScheduleSetupService
{
    Task<ServiceResult<ScheduleOverview>> GetOverviewAsync(CancellationToken cancellationToken = default);

    Task<ServiceResult<ScheduleOverview>> SavePeriodAsync(ExamPeriodInput input, CancellationToken cancellationToken = default);
    Task<ServiceResult<int>> SaveManagedPeriodAsync(int id, ExamPeriodInput input, CancellationToken cancellationToken);
    Task<ServiceResult<int>> SetPeriodActiveAsync(int id, bool active, CancellationToken cancellationToken);

    Task<ServiceResult<ScheduleOverview>> AddSessionAsync(ExamSessionInput input, CancellationToken cancellationToken = default);

    Task<ServiceResult<ScheduleOverview>> UpdateSessionAsync(
        int sessionId,
        ExamSessionInput input,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ScheduleOverview>> RemoveSessionAsync(int sessionId, CancellationToken cancellationToken = default);

    Task<ServiceResult<ScheduleOverview>> AddRoomAsync(RoomInput input, CancellationToken cancellationToken = default);

    Task<ServiceResult<ScheduleOverview>> UpdateRoomAsync(int roomId, RoomInput input, CancellationToken cancellationToken = default);

    Task<ServiceResult<ScheduleOverview>> RemoveRoomAsync(int roomId, CancellationToken cancellationToken = default);

    Task<ServiceResult<ScheduleOverview>> AddRoomSessionAsync(RoomSessionInput input, CancellationToken cancellationToken = default);
    Task<ServiceResult<ScheduleOverview>> ChangeRoomRequirementAsync(int id, int? required, CancellationToken cancellationToken);
}
