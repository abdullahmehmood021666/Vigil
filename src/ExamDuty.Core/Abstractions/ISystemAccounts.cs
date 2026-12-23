using ExamDuty.Core.Common;

namespace ExamDuty.Core.Abstractions;

/// <summary>Manages lower privilege accounts and reads system administration activity.</summary>
public interface ISystemAccounts
{
    Task<ServiceResult<SystemDesk>> GetAsync(string? search, int page, CancellationToken cancellationToken);
    Task<ServiceResult<bool>> CreateCoordinatorAsync(string name, string email, string password, CancellationToken cancellationToken);
    Task<ServiceResult<bool>> ResetAsync(string id, string password, CancellationToken cancellationToken);
    Task<ServiceResult<bool>> ChangeAsync(string id, string? role, bool? active, CancellationToken cancellationToken);
}

public sealed record SystemDesk(PagedResult<SystemAccount> Accounts, int Total, int Active, int Coordinators, int Staff,
    IReadOnlyList<SystemEvent> Activity);

public sealed record SystemAccount(string Id, string Name, string? Email, IReadOnlyList<string> Roles, bool Active, bool CanBeStaff);
public sealed record SystemEvent(DateTime At, string Actor, string Summary, string? Details);
