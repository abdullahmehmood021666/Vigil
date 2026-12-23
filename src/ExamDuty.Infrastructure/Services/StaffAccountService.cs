using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

public sealed class StaffAccountService(
    AppDbContext db, UserManager<ApplicationUser> users, ICurrentUser currentUser) : IStaffAccountService
{
    public async Task<ServiceResult<string>> LinkAsync(int staffId, CancellationToken cancellationToken)
    {
        if (!currentUser.CanManageExams)
        {
            return ServiceResult<string>.Failure("Forbidden", "Exam operations access is required.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CampusService.LockAsync(db, cancellationToken);
        var staff = await db.Staff.SingleOrDefaultAsync(item => item.Id == staffId, cancellationToken);
        if (staff is null || !staff.IsActive || staff.UserId is not null || string.IsNullOrWhiteSpace(staff.Email))
        {
            return ServiceResult<string>.Failure("StaffAccountUnavailable", "Choose an active staff member with a confirmed email and no login.");
        }
        var account = await users.FindByEmailAsync(staff.Email);
        if (account is null || !account.EmailConfirmed ||
            !((await users.GetRolesAsync(account)).SequenceEqual(new[] { RoleNames.Staff })) ||
            await db.Staff.AnyAsync(item => item.UserId == account.Id, cancellationToken))
        {
            return ServiceResult<string>.Failure("StaffLinkUnavailable", "The record must match a confirmed, unlinked Staff account.");
        }
        staff.UserId = account.Id;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, Core.Domain.AuditAction.StaffUpdated, nameof(Core.Domain.Staff),
            staff.Id, "Linked an existing Staff login."));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<string>.Success(staff.Email);
    }

    public async Task<ServiceResult<string>> CreateAsync(int staffId, string password, CancellationToken cancellationToken)
    {
        if (!currentUser.CanManageExams)
        {
            return ServiceResult<string>.Failure("Forbidden", "Coordinator access is required.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var staff = await db.Staff.SingleOrDefaultAsync(item => item.Id == staffId, cancellationToken);
        if (staff is null || !staff.IsActive || staff.UserId is not null || string.IsNullOrWhiteSpace(staff.Email))
        {
            return ServiceResult<string>.Failure("StaffAccountUnavailable", "Choose an active staff member with a confirmed email and no login.");
        }

        if (password.Length is < 12 or > 128)
        {
            return ServiceResult<string>.Failure("InvalidPassword", "Enter a temporary password of 12–128 characters.");
        }

        var account = new ApplicationUser { FullName = staff.FullName, Email = staff.Email, UserName = staff.Email, RequiresPasswordChange = true, EmailConfirmed = true };
        var result = await users.CreateAsync(account, password);
        if (result.Succeeded)
        {
            result = await users.AddToRoleAsync(account, RoleNames.Staff);
        }

        if (!result.Succeeded)
        {
            return ServiceResult<string>.Failure("AccountRejected", string.Join(" ", result.Errors.Select(error => error.Description)));
        }

        staff.UserId = account.Id;
        db.AuditLogs.Add(AuditEntries.Create(currentUser, Core.Domain.AuditAction.StaffUpdated, nameof(Core.Domain.Staff), staff.Id, "Created a staff login."));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<string>.Success(staff.Email);
    }
}
