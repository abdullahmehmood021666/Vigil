using ExamDuty.Infrastructure.Identity;
using ExamDuty.Web.ViewModels.Account;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace ExamDuty.Web.Controllers;

[Route("account")]
public sealed class AccountController(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> users) : Controller
{
    private const int _firstPasswordMinimum = 12;

    [AllowAnonymous]
    [HttpGet("login", Name = "LoginGet")]
    public IActionResult Login(string? returnUrl = null, string? experience = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            if (User.HasClaim(claim => claim.Type == VigilPrincipalFactory.PasswordChangeClaim))
            {
                return LocalRedirect("/account/change-password");
            }
            return RedirectToLocal(returnUrl, User.IsInRole(RoleNames.SuperAdministrator), User.IsInRole(RoleNames.Staff));
        }

        var selected = LoginViewModel.Presentations.ContainsKey(experience ?? string.Empty) ? experience : null;
        var stage = selected is not null ? "form" : Request.Query.ContainsKey("signin") || Url.IsLocalUrl(returnUrl) ? "roles" : "welcome";
        return LoginView(returnUrl, new LoginViewModel { Experience = selected, Stage = stage });
    }

    [AllowAnonymous]
    [HttpPost("login", Name = "LoginPost")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SignInAsync(LoginViewModel model, string? returnUrl = null)
    {
        model.Stage = "form";
        if (!ModelState.IsValid)
        {
            return LoginView(returnUrl, model);
        }

        var result = await signInManager.PasswordSignInAsync(
            model.Email,
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            var user = await users.FindByNameAsync(model.Email);
            if (user?.RequiresPasswordChange == true)
            {
                return LocalRedirect("/account/change-password");
            }
            var roles = user is null ? [] : await users.GetRolesAsync(user);
            return RedirectToLocal(returnUrl, roles.Contains(RoleNames.SuperAdministrator), roles.Contains(RoleNames.Staff));
        }

        if (result.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty, "This account is temporarily locked. Try again later or use the sign-in assistance below.");
        }
        else
        {
            ModelState.AddModelError(string.Empty, "Email address or password is incorrect.");
        }

        return LoginView(returnUrl, model);
    }

    [Authorize]
    [HttpPost("logout", Name = "LogoutPost")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LogoutAsync()
    {
        await signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    [HttpGet("access-denied")]
    public IActionResult AccessDenied() => View();

    [Authorize, HttpGet("change-password")]
    public IActionResult ChangePassword() => PasswordChangeView(new(), User.HasClaim(claim => claim.Type == VigilPrincipalFactory.PasswordChangeClaim));

    [Authorize, HttpPost("change-password"), ValidateAntiForgeryToken, ActionName("ChangePassword")]
    public async Task<IActionResult> ChangePasswordAsync(PasswordChange model)
    {
        var user = await users.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        var firstChange = user.RequiresPasswordChange;
        if (!ModelState.IsValid)
        {
            return PasswordChangeView(model, firstChange);
        }
        if (firstChange && model.New.Length < _firstPasswordMinimum)
        {
            ModelState.AddModelError(nameof(model.New), $"Use at least {_firstPasswordMinimum} characters for your first password change.");
        }
        if (firstChange && model.Current == model.New)
        {
            ModelState.AddModelError(nameof(model.New), "Choose a password different from your current password.");
        }
        if (!ModelState.IsValid)
        {
            return PasswordChangeView(model, firstChange);
        }
        user.RequiresPasswordChange = false;
        var result = await users.ChangePasswordAsync(user, model.Current, model.New);
        if (!result.Succeeded)
        {
            user.RequiresPasswordChange = firstChange;
            foreach (var error in result.Errors)
            {
                var field = error.Code == nameof(IdentityErrorDescriber.PasswordMismatch) ? nameof(model.Current)
                    : error.Code.StartsWith("Password", StringComparison.Ordinal) ? nameof(model.New) : string.Empty;
                ModelState.AddModelError(field, field == nameof(model.Current) ? "The current password is incorrect." : error.Description);
            }
            return PasswordChangeView(model, firstChange);
        }

        await signInManager.RefreshSignInAsync(user);
        TempData["StatusMessage"] = "Password changed.";
        return firstChange
            ? RedirectToLocal(null, User.IsInRole(RoleNames.SuperAdministrator), User.IsInRole(RoleNames.Staff))
            : RedirectToAction(nameof(ChangePassword));
    }

    private ViewResult PasswordChangeView(PasswordChange model, bool firstChange)
    {
        var policy = users.Options.Password;
        var minimum = firstChange ? Math.Max(policy.RequiredLength, _firstPasswordMinimum) : policy.RequiredLength;
        var requirements = new List<string> { $"Use {minimum}–128 characters" };
        if (policy.RequireUppercase) { requirements.Add("an uppercase letter"); }
        if (policy.RequireLowercase) { requirements.Add("a lowercase letter"); }
        if (policy.RequireDigit) { requirements.Add("a number"); }
        if (policy.RequireNonAlphanumeric) { requirements.Add("a symbol"); }
        ViewData["PasswordRequirements"] = string.Join(", ", requirements) + ".";
        ViewData["FirstPasswordChange"] = firstChange;
        return View("ChangePassword", model);
    }

    [Authorize, HttpGet("settings")]
    public async Task<IActionResult> SettingsAsync()
    {
        var user = await users.GetUserAsync(User);
        return user is null ? Challenge() : View("Profile", new ProfileInput { DisplayName = user.FullName });
    }

    [Authorize, HttpPost("settings"), ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettingsAsync(ProfileInput input)
    {
        var user = await users.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        if (!ModelState.IsValid)
        {
            return View("Profile", input);
        }

        user.FullName = input.DisplayName.Trim();
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, "The profile could not be saved. Reload the page and try again.");
            return View("Profile", input);
        }
        await signInManager.RefreshSignInAsync(user);
        TempData["StatusMessage"] = "Profile saved.";
        return LocalRedirect("/account/settings");
    }

    private IActionResult RedirectToLocal(string? returnUrl, bool administrator, bool staff)
    {
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && AllowedReturn(returnUrl, administrator, staff))
        {
            return LocalRedirect(returnUrl);
        }

        return LocalRedirect(administrator ? "/system" : staff ? "/my-duties" : "/dashboard");
    }

    private static bool AllowedReturn(string url, bool administrator, bool staff)
    {
        var path = new PathString(url.TrimStart('~').Split('?', '#')[0]);
        if (path.StartsWithSegments("/account/settings") || path.StartsWithSegments("/account/change-password"))
        {
            return true;
        }

        if (administrator)
        {
            return !path.StartsWithSegments("/my-duties");
        }

        if (staff)
        {
            return path.StartsWithSegments("/my-duties");
        }

        return !path.StartsWithSegments("/system") && !path.StartsWithSegments("/my-duties");
    }

    private IActionResult LoginView(string? returnUrl, LoginViewModel model)
    {
        ViewData["ReturnUrl"] = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        return View("Login", model);
    }
}
