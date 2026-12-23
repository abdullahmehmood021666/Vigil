using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ExamDuty.Web.ViewModels.Account;

public sealed class LoginViewModel
{
    [Required]
    [EmailAddress]
    [StringLength(256)]
    [Display(Name = "Email address")]
    public string Email { get; set; } = string.Empty;

    [Required]
    [DataType(DataType.Password)]
    [Display(Name = "Password")]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Keep me signed in")]
    public bool RememberMe { get; set; }
    [StringLength(16)]
    public string? Experience { get; set; }

    [BindNever]
    public string Stage { get; set; } = "welcome";

    public static IReadOnlyDictionary<string, SignInPresentation> Presentations { get; } =
        new Dictionary<string, SignInPresentation>(StringComparer.Ordinal)
        {
            ["admin"] = new("Super Administrator", "System administration", "Sign in to manage system access and administration.", "Having trouble signing in? Contact your authorized system owner.", "shield", "Manage system accounts and access."),
            ["coordinator"] = new("Exam Coordinator", "Coordinator workspace", "Sign in to manage examinations, staff and duty allocations.", "Need assistance? Contact your system administrator.", "calendar", "Build schedules, resolve conflicts, and publish rosters."),
            ["staff"] = new("Staff / Invigilator", "Your duty workspace", "Sign in to view your assigned duties and examination updates.", "Need an account or help signing in? Contact your exam coordinator.", "roster", "See your published duties and roster updates.")
        };

    public SignInPresentation Presentation => Presentations.TryGetValue(Experience ?? string.Empty, out var selected)
        ? selected
        : new("Vigil", "Sign in to Vigil", "Use the email linked to your account.", "Need help? Contact the person who created your account.", "", "");
}

public sealed record SignInPresentation(string Role, string Heading, string Description, string Help, string Icon, string Summary);
