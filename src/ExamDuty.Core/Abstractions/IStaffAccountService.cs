using ExamDuty.Core.Common;

namespace ExamDuty.Core.Abstractions;

public interface IStaffAccountService
{
    Task<ServiceResult<string>> LinkAsync(int staffId, CancellationToken cancellationToken);
    Task<ServiceResult<string>> CreateAsync(int staffId, string password, CancellationToken cancellationToken);
}
