using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;

namespace ExamDuty.Core.Abstractions;

/// <summary>Publishes immutable versions of the active period and reads their history.</summary>
public interface IPublishService
{
    Task<ServiceResult<VersionIndex>> ListAsync(CancellationToken cancellationToken, int? periodId = null);
    Task<ServiceResult<VersionSheet>> GetAsync(int number, CancellationToken cancellationToken, int? periodId = null);
    Task<ServiceResult<VersionComparison>> CompareAsync(int from, int to, CancellationToken cancellationToken, int? periodId = null);
    Task<ServiceResult<int>> PublishAsync(string? note, bool confirmVacancies, CancellationToken cancellationToken, int? periodId = null);
    Task<ServiceResult<int>> StartRevisionAsync(CancellationToken cancellationToken, int? periodId = null);
}

public sealed record VersionIndex(RosterStatus? Status, IReadOnlyList<VersionSummary> Versions, int Assigned, int Vacancies,
    int? PeriodId, string? PeriodName, bool IsActive);
public sealed record VersionSummary(int Number, DateTime PublishedAt, string PublishedBy, string? Note, int Duties, int Vacancies);
public sealed record SnapshotDuty(int StaffId, string StaffName, string EmployeeNumber, string CourseCode, string CourseTitle,
    string Room, DateOnly Date, TimeOnly Starts, TimeOnly Ends, decimal Hours);
public sealed record VersionSheet(VersionSummary Version, IReadOnlyList<SnapshotDuty> Duties);
public sealed record VersionComparison(int From, int To, IReadOnlyList<SnapshotDuty> Added,
    IReadOnlyList<SnapshotDuty> Removed, IReadOnlyList<SnapshotDuty> Unchanged);

/// <summary>Delivers notices after the database transaction has committed.</summary>
public interface IRealtimeNotifier
{
    Task NotifyAsync(int staffId, string message, CancellationToken cancellationToken);
}
