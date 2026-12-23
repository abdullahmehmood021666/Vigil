using Microsoft.AspNetCore.Identity;

namespace ExamDuty.Infrastructure.Identity;

/// <summary>An application account with a display name for audit history.</summary>
public sealed class ApplicationUser : IdentityUser
{
    public bool RequiresPasswordChange { get; set; }
    public string FullName { get; set; } = string.Empty;
}
