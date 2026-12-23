using System.Text.Json;
using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ExamDuty.Infrastructure.Persistence.Seeding;

/// <summary>Creates the first administrator only when the host explicitly configures a new account.</summary>
public sealed class AdminBootstrap(
    AppDbContext db, RoleManager<IdentityRole> roles, UserManager<ApplicationUser> users,
    IOptions<AdminBootstrapOptions> settings)
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @result int; EXEC @result = sp_getapplock @Resource = 'Vigil.IdentityBootstrap', @LockMode = 'Exclusive', @LockOwner = 'Transaction'; IF @result < 0 THROW 50001, 'Identity bootstrap lock unavailable', 1;",
            cancellationToken);
        foreach (var role in new[] { RoleNames.SuperAdministrator, RoleNames.Coordinator, RoleNames.Staff })
        {
            if (!await roles.RoleExistsAsync(role))
            {
                Require(await roles.CreateAsync(new IdentityRole(role)));
            }
        }

        var options = settings.Value;
        if ((await users.GetUsersInRoleAsync(RoleNames.SuperAdministrator)).Count == 0 &&
            (!string.IsNullOrWhiteSpace(options.Email) || !string.IsNullOrWhiteSpace(options.Password)))
        {
            var email = options.Email?.Trim();
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(options.Password) ||
                email.Length > 256 || options.Password.Length is < 12 or > 128)
            {
                throw new InvalidOperationException("Configure an administrator email and a private password of 12–128 characters.");
            }
            if (await users.FindByEmailAsync(email) is not null || await users.FindByNameAsync(email) is not null)
            {
                throw new InvalidOperationException("Administrator bootstrap requires a new, unused account email.");
            }

            var name = string.IsNullOrWhiteSpace(options.DisplayName) ? "Vigil Administrator" : options.DisplayName.Trim();
            if (name.Length > 100)
            {
                throw new InvalidOperationException("The administrator display name must be no longer than 100 characters.");
            }
            var account = new ApplicationUser { Email = email, UserName = email, FullName = name, EmailConfirmed = true };
            Require(await users.CreateAsync(account, options.Password));
            Require(await users.AddToRoleAsync(account, RoleNames.SuperAdministrator));
            db.AuditLogs.Add(new AuditLog
            {
                Timestamp = DateTime.UtcNow,
                UserId = account.Id,
                UserName = "Host bootstrap",
                Action = AuditAction.SystemAccountCreated,
                EntityType = "IdentityUser",
                Summary = "Provisioned the initial administrator.",
                NewValue = JsonSerializer.Serialize(new { Target = account.Id, account.Email, Role = RoleNames.SuperAdministrator })
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Vigil Identity bootstrap was rejected. Check the configured account and password policy.");
        }
    }
}
