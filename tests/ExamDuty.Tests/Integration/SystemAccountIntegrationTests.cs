using System.Net;
using System.Text.RegularExpressions;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Persistence.Seeding;
using ExamDuty.Tests.Support;
using ExamDuty.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class SystemAccountIntegrationTests
{
    private const string _adminEmail = "administrator@example.test";
    private const string _newEmail = "coordinator-added@example.test";

    [Fact]
    public async Task SystemDesk_EnforcesRolesAndAuditsAccountLifecycleAsync()
    {
        using var factory = new TestApplicationFactory { AdministratorEmail = _adminEmail };
        var clientOptions = new WebApplicationFactoryClientOptions { AllowAutoRedirect = false };
        using var administrator = factory.CreateClient(clientOptions);
        using var coordinator = factory.CreateClient(clientOptions);
        using var newCoordinator = factory.CreateClient(clientOptions);

        using var anonymous = await administrator.GetAsync("/system");
        Assert.Equal("/account/login", anonymous.Headers.Location?.AbsolutePath);
        using var wrongExperience = await SignInAsync(administrator, _adminEmail, "coordinator");
        Assert.Equal("/system", wrongExperience.Headers.Location?.OriginalString);
        using var adminSchedule = await administrator.GetAsync("/schedule");
        Assert.Equal(HttpStatusCode.OK, adminSchedule.StatusCode);
        using var existing = await SignInAsync(coordinator, factory.CoordinatorEmail, "admin");
        Assert.Equal("/dashboard", existing.Headers.Location?.OriginalString);
        using var denied = await coordinator.GetAsync("/system");
        Assert.Equal("/account/access-denied", denied.Headers.Location?.AbsolutePath);
        var coordinatorToken = ReadToken(await coordinator.GetStringAsync("/account/settings"));
        using var deniedUpdate = await PostAsync(coordinator, "/system/coordinators", coordinatorToken, []);
        Assert.Equal("/account/access-denied", deniedUpdate.Headers.Location?.AbsolutePath);
        using var missingToken = await administrator.PostAsync("/system/coordinators", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);

        var adminToken = ReadToken(await administrator.GetStringAsync("/system"));
        using var create = await PostAsync(administrator, "/system/coordinators", adminToken,
            [new("Name", "New Coordinator"), new("Email", _newEmail), new("Password", TestApplicationFactory.CoordinatorPassword)]);
        Assert.Equal("/system", create.Headers.Location?.OriginalString);
        Assert.Contains("Coordinator account created.", await administrator.GetStringAsync("/system"));

        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var account = Assert.IsType<ApplicationUser>(await users.FindByEmailAsync(_newEmail));
        var root = Assert.IsType<ApplicationUser>(await users.FindByEmailAsync(_adminEmail));
        using var badRole = await PostAsync(administrator, $"/system/users/{account.Id}/role", adminToken, [new("role", "SuperAdministrator")]);
        Assert.Contains("Choose an allowed role", await administrator.GetStringAsync("/system"));
        using var protectedAccount = await PostAsync(administrator, $"/system/users/{root.Id}/status", adminToken, [new("active", "false")]);
        Assert.Contains("Administrator accounts are protected", await administrator.GetStringAsync("/system"));
        using var login = await SignInAsync(newCoordinator, _newEmail, "staff");
        Assert.Equal("/account/change-password", login.Headers.Location?.OriginalString);
        using var restricted = await newCoordinator.GetAsync("/dashboard");
        Assert.Equal("/account/change-password", restricted.Headers.Location?.OriginalString);
        const string newPassword = "NewPassword!2026Fixture";
        var changePage = await newCoordinator.GetStringAsync("/account/change-password");
        Assert.Contains("12–128 characters", WebUtility.HtmlDecode(changePage));
        var changeToken = ReadToken(changePage);
        using var shortPassword = await PostAsync(newCoordinator, "/account/change-password", changeToken,
            [new("Current", TestApplicationFactory.CoordinatorPassword), new("New", "Short!2026"), new("Confirm", "Short!2026")]);
        Assert.Contains("Use at least 12 characters", await shortPassword.Content.ReadAsStringAsync());
        using var wrongCurrent = await PostAsync(newCoordinator, "/account/change-password", changeToken,
            [new("Current", "Incorrect!2026"), new("New", newPassword), new("Confirm", newPassword)]);
        Assert.Contains("The current password is incorrect.", await wrongCurrent.Content.ReadAsStringAsync());
        using var mismatch = await PostAsync(newCoordinator, "/account/change-password", changeToken,
            [new("Current", TestApplicationFactory.CoordinatorPassword), new("New", newPassword), new("Confirm", "Mismatch!2026")]);
        Assert.Contains("The confirmation must match the new password.", await mismatch.Content.ReadAsStringAsync());
        using var stillRestricted = await newCoordinator.GetAsync("/dashboard");
        Assert.Equal("/account/change-password", stillRestricted.Headers.Location?.OriginalString);
        using var changed = await PostAsync(newCoordinator, "/account/change-password", changeToken,
            [new("Current", TestApplicationFactory.CoordinatorPassword), new("New", newPassword), new("Confirm", newPassword)]);
        Assert.Equal("/dashboard", changed.Headers.Location?.OriginalString);
        Assert.Contains("Exam duty overview", await newCoordinator.GetStringAsync("/dashboard"));
        scope.ServiceProvider.GetRequiredService<AppDbContext>().ChangeTracker.Clear();
        Assert.False((await users.FindByIdAsync(account.Id))!.RequiresPasswordChange);

        using var disable = await PostAsync(administrator, $"/system/users/{account.Id}/status", adminToken, [new("active", "false")]);
        var desk = await administrator.GetStringAsync("/system");
        Assert.Contains("Deactivated an account.", desk);
        using var revoked = await newCoordinator.GetAsync("/dashboard");
        Assert.Equal("/account/login", revoked.Headers.Location?.AbsolutePath);
        using var blocked = await SignInAsync(newCoordinator, _newEmail, "coordinator", newPassword);
        Assert.Contains("temporarily locked", await blocked.Content.ReadAsStringAsync());

        using var enable = await PostAsync(administrator, $"/system/users/{account.Id}/status", adminToken, [new("active", "true")]);
        Assert.Contains("Activated an account.", await administrator.GetStringAsync("/system"));
        using var restored = await SignInAsync(newCoordinator, _newEmail, "coordinator", newPassword);
        Assert.Equal("/dashboard", restored.Headers.Location?.OriginalString);
        using var reset = await PostAsync(administrator, $"/system/users/{account.Id}/reset", adminToken,
            [new("password", TestApplicationFactory.CoordinatorPassword)]);
        Assert.Equal("/system", reset.Headers.Location?.OriginalString);
        using var resetSignIn = await SignInAsync(newCoordinator, _newEmail, "coordinator");
        Assert.Equal("/account/change-password", resetSignIn.Headers.Location?.OriginalString);
        Assert.DoesNotContain("Deactivated an account.", await coordinator.GetStringAsync("/history"));
    }

    [Fact]
    public async Task AdministratorBootstrap_RejectsExistingCoordinatorInsteadOfPromotingAsync()
    {
        using var factory = new TestApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var bootstrap = new AdminBootstrap(provider.GetRequiredService<AppDbContext>(),
            provider.GetRequiredService<RoleManager<IdentityRole>>(), users,
            Options.Create(new AdminBootstrapOptions { Email = factory.CoordinatorEmail, Password = TestApplicationFactory.CoordinatorPassword }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => bootstrap.InitializeAsync(default));
        var account = Assert.IsType<ApplicationUser>(await users.FindByEmailAsync(factory.CoordinatorEmail));
        Assert.True(await users.IsInRoleAsync(account, RoleNames.Coordinator));
        Assert.False(await users.IsInRoleAsync(account, RoleNames.SuperAdministrator));
        Assert.True(await users.CheckPasswordAsync(account, TestApplicationFactory.CoordinatorPassword));
    }

    [Fact]
    public async Task LocalAdministratorReset_ChangesOnlyAdministratorCredentialAsync()
    {
        using var factory = new TestApplicationFactory { AdministratorEmail = _adminEmail };
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = provider.GetRequiredService<AppDbContext>();
        var administrator = Assert.IsType<ApplicationUser>(await users.FindByEmailAsync(_adminEmail));
        var coordinator = Assert.IsType<ApplicationUser>(await users.FindByEmailAsync(factory.CoordinatorEmail));
        const string updatedPassword = "LocalAdminReset!2026Fixture";

        Assert.False((await LocalAdministratorPassword.ResetExistingAsync(users, db, coordinator, updatedPassword)).Succeeded);
        Assert.True((await LocalAdministratorPassword.ResetExistingAsync(users, db, administrator, updatedPassword)).Succeeded);
        Assert.True(await users.CheckPasswordAsync(coordinator, TestApplicationFactory.CoordinatorPassword));
        Assert.False(await users.CheckPasswordAsync(administrator, TestApplicationFactory.CoordinatorPassword));
        Assert.True(await users.CheckPasswordAsync(administrator, updatedPassword));

        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var token = ReadToken(await browser.GetStringAsync("/account/login"));
        using var response = await PostAsync(browser, "/account/login", token,
            [new("Email", _adminEmail), new("Password", updatedPassword), new("Experience", "admin")]);
        Assert.Equal("/system", response.Headers.Location?.OriginalString);
        Assert.Contains("Updated the administrator password from the local console.", await browser.GetStringAsync("/system"));
    }

    private static async Task<HttpResponseMessage> SignInAsync(HttpClient client, string email, string experience, string password = TestApplicationFactory.CoordinatorPassword)
    {
        var token = ReadToken(await client.GetStringAsync("/account/login"));
        return await PostAsync(client, "/account/login", token,
            [new("Email", email), new("Password", password), new("Experience", experience)]);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string token,
        IEnumerable<KeyValuePair<string, string>> fields)
    {
        using var content = new FormUrlEncodedContent(fields.Append(new("__RequestVerificationToken", token)));
        return await client.PostAsync(path, content);
    }

    private static string ReadToken(string html)
    {
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        return token;
    }
}
