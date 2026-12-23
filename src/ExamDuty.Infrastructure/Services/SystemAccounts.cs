using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Common;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Infrastructure.Services;

public sealed class SystemAccounts(AppDbContext db, UserManager<ApplicationUser> users, ICurrentUser actor) : ISystemAccounts
{
    private static readonly DateTimeOffset _disabledUntil = DateTimeOffset.MaxValue;

    public async Task<ServiceResult<SystemDesk>> GetAsync(string? search, int page, CancellationToken cancellationToken)
    {
        if (!actor.IsSuperAdministrator)
        {
            return Forbidden<SystemDesk>();
        }

        var query = db.Users.AsNoTracking();
        var total = await query.CountAsync(cancellationToken);
        var active = await query.CountAsync(user => user.LockoutEnd == null || user.LockoutEnd != _disabledUntil, cancellationToken);
        var memberships = from membership in db.UserRoles.AsNoTracking()
                          join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
                          select new { membership.UserId, role.Name };
        var coordinatorCount = await memberships.CountAsync(item => item.Name == RoleNames.Coordinator, cancellationToken);
        var staffCount = await memberships.CountAsync(item => item.Name == RoleNames.Staff, cancellationToken);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(user => user.FullName.Contains(term) || (user.Email != null && user.Email.Contains(term)));
        }

        const int pageSize = 20;
        var matching = await query.CountAsync(cancellationToken);
        page = Math.Clamp(page, 1, Math.Max(1, (matching + pageSize - 1) / pageSize));
        var rows = await query.OrderBy(user => user.FullName).ThenBy(user => user.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(user => new { user.Id, user.FullName, user.Email, user.LockoutEnd }).ToListAsync(cancellationToken);
        var ids = rows.Select(user => user.Id).ToArray();
        var assignments = (await memberships.Where(item => ids.Contains(item.UserId)).ToListAsync(cancellationToken))
            .ToLookup(item => item.UserId, item => item.Name!);
        var linked = await db.Staff.AsNoTracking().Where(item => item.IsActive && item.UserId != null && ids.Contains(item.UserId))
            .Select(item => item.UserId).ToListAsync(cancellationToken);
        var accounts = rows.Select(row => new SystemAccount(row.Id, row.FullName, row.Email, assignments[row.Id].ToArray(),
            row.LockoutEnd != _disabledUntil, linked.Contains(row.Id))).ToArray();
        var activity = await db.AuditLogs.AsNoTracking()
            .Where(item => item.Action == AuditAction.SystemAccountCreated || item.Action == AuditAction.SystemAccountChanged)
            .OrderByDescending(item => item.Timestamp).ThenByDescending(item => item.Id).Take(25)
            .Select(item => new SystemEvent(item.Timestamp, item.UserName, item.Summary, item.NewValue)).ToListAsync(cancellationToken);
        return ServiceResult<SystemDesk>.Success(new(new(accounts, page, pageSize, matching), total, active, coordinatorCount, staffCount, activity));
    }

    public async Task<ServiceResult<bool>> CreateCoordinatorAsync(string name, string email, string password, CancellationToken cancellationToken)
    {
        if (!actor.IsSuperAdministrator)
        {
            return Forbidden<bool>();
        }

        name = name.Trim();
        email = email.Trim();
        if (name.Length is < 1 or > 100 || email.Length is < 3 or > 256 || password.Length is < 12 or > 128)
        {
            return ServiceResult<bool>.Failure("InvalidAccount", "Enter a display name, email, and a temporary password of 12–128 characters.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var account = new ApplicationUser { FullName = name, Email = email, UserName = email, EmailConfirmed = true, RequiresPasswordChange = true };
        var result = await users.CreateAsync(account, password);
        if (result.Succeeded)
        {
            result = await users.AddToRoleAsync(account, RoleNames.Coordinator);
        }

        if (!result.Succeeded)
        {
            return Failed(result);
        }

        db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.SystemAccountCreated, "IdentityUser", 0,
            "Created a coordinator account.", after: new { Target = account.Id, account.Email, Role = RoleNames.Coordinator }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<bool>> ChangeAsync(string id, string? role, bool? active, CancellationToken cancellationToken)
    {
        if (!actor.IsSuperAdministrator)
        {
            return Forbidden<bool>();
        }

        if ((role is null) == (active is null) || (role is not null && role is not (RoleNames.Staff or RoleNames.Coordinator)))
        {
            return ServiceResult<bool>.Failure("InvalidChange", "Choose an allowed role or account status.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var account = await users.FindByIdAsync(id);
        if (account is null)
        {
            return ServiceResult<bool>.Failure("AccountNotFound", "The account could not be found.");
        }

        var roles = await users.GetRolesAsync(account);
        if (account.Id == actor.Id || roles.Contains(RoleNames.SuperAdministrator))
        {
            return ServiceResult<bool>.Failure("ProtectedAccount", "Administrator accounts are protected from changes in this workspace.");
        }

        var before = new { Roles = roles, Active = account.LockoutEnd != _disabledUntil };
        IdentityResult result;
        if (role is not null)
        {
            if (role == RoleNames.Staff && !await db.Staff.AnyAsync(item => item.UserId == id && item.IsActive, cancellationToken))
            {
                return ServiceResult<bool>.Failure("StaffLinkRequired", "The Staff role requires an active linked staff record.");
            }

            var obsolete = roles.Where(item => item is RoleNames.Coordinator or RoleNames.Staff && item != role).ToArray();
            result = obsolete.Length == 0 ? IdentityResult.Success : await users.RemoveFromRolesAsync(account, obsolete);
            if (result.Succeeded && !roles.Contains(role))
            {
                result = await users.AddToRoleAsync(account, role);
            }
        }
        else
        {
            if (active == true && account.LockoutEnd != _disabledUntil)
            {
                return ServiceResult<bool>.Success(true);
            }

            result = account.LockoutEnabled ? IdentityResult.Success : await users.SetLockoutEnabledAsync(account, true);
            if (result.Succeeded)
            {
                result = await users.SetLockoutEndDateAsync(account, active == true ? null : _disabledUntil);
            }

            if (result.Succeeded && active == true)
            {
                result = await users.ResetAccessFailedCountAsync(account);
            }
        }
        if (result.Succeeded)
        {
            result = await users.UpdateSecurityStampAsync(account);
        }

        if (!result.Succeeded)
        {
            return Failed(result);
        }

        db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.SystemAccountChanged, "IdentityUser", 0,
            role is not null ? "Changed an account role." : active == true ? "Activated an account." : "Deactivated an account.",
            before, new { Target = account.Id, account.Email, Role = role, Active = active }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<bool>> ResetAsync(string id, string password, CancellationToken ct)
    {
        if (!actor.IsSuperAdministrator)
        {
            return Forbidden<bool>();
        }
        if (password.Length is < 12 or > 128)
        {
            return ServiceResult<bool>.Failure("InvalidPassword", "Enter a temporary password of 12–128 characters.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var account = await users.FindByIdAsync(id);
        if (account is null || account.Id == actor.Id || await users.IsInRoleAsync(account, RoleNames.SuperAdministrator))
        {
            return ServiceResult<bool>.Failure("ProtectedAccount", "Choose an existing Coordinator or Staff account.");
        }
        account.RequiresPasswordChange = true;
        var token = await users.GeneratePasswordResetTokenAsync(account);
        var reset = await users.ResetPasswordAsync(account, token, password);
        if (!reset.Succeeded)
        {
            return Failed(reset);
        }
        db.AuditLogs.Add(AuditEntries.Create(actor, AuditAction.SystemAccountChanged, "IdentityUser", 0,
            "Reset an account password and required a password change.", after: new { Target = account.Id, account.Email }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<bool>.Success(true);
    }

    private static ServiceResult<T> Forbidden<T>() => ServiceResult<T>.Failure("Forbidden", "System Administrator access is required.");
    private static ServiceResult<bool> Failed(IdentityResult result) =>
        ServiceResult<bool>.Failure("IdentityRejected", string.Join(" ", result.Errors.Select(error => error.Description)));
}
