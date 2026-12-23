using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace ExamDuty.Infrastructure.Identity;

public sealed class VigilPrincipalFactory(
    UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>(users, roles, options)
{
    public const string PasswordChangeClaim = "vigil:password-change";
    public const string DisplayNameClaim = "vigil:display-name";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(DisplayNameClaim, string.IsNullOrWhiteSpace(user.FullName) ? user.Email ?? "Vigil user" : user.FullName));
        if (user.RequiresPasswordChange)
        {
            identity.AddClaim(new Claim(PasswordChangeClaim, "required"));
        }
        return identity;
    }
}
