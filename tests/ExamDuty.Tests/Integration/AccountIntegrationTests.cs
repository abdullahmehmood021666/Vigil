using System.Net;
using System.Text.RegularExpressions;
using ExamDuty.Tests.Support;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class AccountIntegrationTests
{
    [Fact]
    public async Task Root_OpensLoginPageAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    [Trait("Req", "FR-01")]
    public async Task LoginPage_RendersVigilBrandAndAntiforgeryTokenAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/account/login");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Sign in to Vigil", html);
        Assert.Contains("__RequestVerificationToken", html);
        Assert.Contains("action=\"/account/login\"", html);
        Assert.Contains("data-cinema-video", html);
        Assert.Contains("login-poster.webp", html);
    }

    [Fact]
    public async Task AboutPage_IsPublicAndDoesNotAutoplayAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/about");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("About Vigil", html);
        Assert.Contains("story-clock.mp4", html);
        Assert.Contains("story-writing.mp4", html);
        Assert.DoesNotContain("campus-walkthrough.mp4", html);
        Assert.Contains("preload=\"none\"", html);
        Assert.DoesNotContain("autoplay", html, StringComparison.OrdinalIgnoreCase);
        using var source = await client.GetAsync("/media/images/01-login-hero-02.jpg");
        Assert.Equal(HttpStatusCode.NotFound, source.StatusCode);
    }

    [Theory]
    [InlineData("admin", "System administration", "Contact your authorized system owner.")]
    [InlineData("coordinator", "Coordinator workspace", "Contact your system administrator.")]
    [InlineData("staff", "Your duty workspace", "Contact your exam coordinator.")]
    public async Task SelectedPresentation_SurvivesRejectedSignInAsync(string experience, string heading, string help)
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync($"/account/login?signin=1&experience={experience}");
        Assert.Contains($"data-role-heading>{heading}</h1>", html);
        Assert.Contains("vigil.ico", html);
        Assert.Contains("vigil-mark-80.webp", html);
        using var response = await client.PostAsync("/account/login", new FormUrlEncodedContent([
            new("Email", factory.CoordinatorEmail), new("Password", "IncorrectPhoto!2026"),
            new("Experience", experience), new("__RequestVerificationToken", ReadToken(html))]));
        var failed = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"data-role-heading>{heading}</h1>", failed);
        Assert.Contains(help + "</p>", failed);
        Assert.Contains("Email address or password is incorrect.", failed);
    }

    [Fact]
    public async Task WelcomeMedia_IsProgressivelyLoadedAndRangeServedAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/account/login");
        Assert.Contains("data-scene-template", html);
        Assert.Contains("disablepictureinpicture", html);
        Assert.Contains("data-src=\"/media/optimized/login-loop.mp4\"", html);
        Assert.DoesNotContain(" src=\"/media/optimized/login-loop.mp4\"", html);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/media/optimized/login-loop.mp4");
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 4095);
        using var clip = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.PartialContent, clip.StatusCode);
        Assert.Equal(0, clip.Content.Headers.ContentRange?.From);
        Assert.Equal(4095, clip.Content.Headers.ContentRange?.To);
        using var favicon = await client.GetAsync("/img/vigil.ico");
        Assert.Equal(HttpStatusCode.OK, favicon.StatusCode);
    }

    [Fact]
    public async Task PublicSignInLinks_UseServerRenderedRoleChooserAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        foreach (var page in new[] { "/account/login", "/about" })
        {
            var html = await client.GetStringAsync(page);
            var links = Regex.Matches(html, "<a(?=[^>]*data-auth-go=\"roles\")(?=[^>]*href=\"(/account/login[^\"]*)\")[^>]*>");
            Assert.NotEmpty(links);
            foreach (Match link in links)
            {
                var destination = WebUtility.HtmlDecode(link.Groups[1].Value);
                Assert.Contains("signin=true", destination);
                var chooser = await client.GetStringAsync(destination);
                Assert.Contains("data-public-stage=\"roles\"", chooser);
                Assert.Contains("Who are you?", chooser);
                Assert.Contains("data-account-type=\"admin\"", chooser);
                Assert.Contains("data-account-type=\"coordinator\"", chooser);
                Assert.Contains("data-account-type=\"staff\"", chooser);
            }
        }
        var legacyLink = await client.GetStringAsync("/account/login?signin=1#sign-in");
        Assert.Contains("data-public-stage=\"roles\"", legacyLink);
    }

    [Fact]
    public async Task ChallengedSignIn_PreservesDestinationThroughRoleSelectionAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        var challenge = await client.GetStringAsync("/schedule");
        Assert.Contains("data-public-stage=\"roles\"", challenge);
        var page = await client.GetStringAsync("/account/login?experience=staff&returnUrl=%2Fschedule");
        Assert.Contains("data-public-stage=\"form\"", page);
        Assert.Contains("data-role-heading>Your duty workspace</h1>", page);
        using var response = await client.PostAsync("/account/login?returnUrl=%2Fschedule",
            LoginForm(ReadToken(page), factory.CoordinatorEmail, TestApplicationFactory.CoordinatorPassword));
        Assert.Equal("/schedule", response.RequestMessage?.RequestUri?.AbsolutePath);
        Assert.Contains("Exam schedule setup", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PasswordPage_HasOneRevealControlPerFieldAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        var token = await GetAntiforgeryTokenAsync(client);
        using var signedIn = await client.PostAsync("/account/login",
            LoginForm(token, factory.CoordinatorEmail, TestApplicationFactory.CoordinatorPassword));
        var html = await client.GetStringAsync("/account/change-password");
        Assert.Equal(3, Regex.Matches(html, "data-password-toggle").Count);
        foreach (var field in new[] { "Current", "New", "Confirm" })
        {
            Assert.Single(Regex.Matches(html, $"aria-controls=\"{field}\""));
        }
    }

    [Fact]
    [Trait("Req", "NFR-02")]
    public async Task CoordinatorLogin_ValidCredentials_OpensDashboardAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var token = await GetAntiforgeryTokenAsync(client);

        using var response = await client.PostAsync("/account/login", LoginForm(token, factory.CoordinatorEmail, TestApplicationFactory.CoordinatorPassword));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("dashboard", response.Headers.Location?.OriginalString, StringComparison.OrdinalIgnoreCase);

        var dashboard = await client.GetAsync("/dashboard");
        var html = await dashboard.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
        Assert.Contains("Exam duty overview", html);
    }

    [Fact]
    [Trait("Req", "NFR-02")]
    public async Task Login_FiveFailedAttempts_LocksAccountAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        var token = await GetAntiforgeryTokenAsync(client);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostAsync("/account/login", LoginForm(token, factory.CoordinatorEmail, "WrongPassword!2026"));
        }

        var lockedResponse = await client.PostAsync(
            "/account/login",
            LoginForm(token, factory.CoordinatorEmail, TestApplicationFactory.CoordinatorPassword));
        var html = await lockedResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, lockedResponse.StatusCode);
        Assert.Contains("temporarily locked", html);
    }

    private static async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
    {
        return ReadToken(await client.GetStringAsync("/account/login"));
    }

    [Fact]
    public async Task AccountSettings_UpdatesDisplayNameAndChangesPasswordAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient();
        var token = await GetAntiforgeryTokenAsync(client);
        using var login = await client.PostAsync("/account/login", LoginForm(token, factory.CoordinatorEmail, TestApplicationFactory.CoordinatorPassword));
        Assert.Contains("Exam duty overview", await login.Content.ReadAsStringAsync());

        using var rename = await client.PostAsync("/account/settings", new FormUrlEncodedContent([
            new("DisplayName", "Exam Desk Reviewer"),
            new("__RequestVerificationToken", ReadToken(await client.GetStringAsync("/account/settings")))]));
        Assert.Contains("Profile saved.", await rename.Content.ReadAsStringAsync());
        Assert.Contains("Welcome, Exam Desk Reviewer", await client.GetStringAsync("/dashboard"));

        const string newPassword = "NewVigilTest!2026Review";
        using var changed = await client.PostAsync("/account/change-password", new FormUrlEncodedContent([
            new("Current", TestApplicationFactory.CoordinatorPassword), new("New", newPassword), new("Confirm", newPassword),
            new("__RequestVerificationToken", ReadToken(await client.GetStringAsync("/account/change-password")))]));
        Assert.Contains("Password changed.", await changed.Content.ReadAsStringAsync());

        using var fresh = factory.CreateClient();
        var freshToken = await GetAntiforgeryTokenAsync(fresh);
        using var rejected = await fresh.PostAsync("/account/login", LoginForm(freshToken, factory.CoordinatorEmail, TestApplicationFactory.CoordinatorPassword));
        Assert.Contains("Email address or password is incorrect.", await rejected.Content.ReadAsStringAsync());
        using var accepted = await fresh.PostAsync("/account/login", LoginForm(freshToken, factory.CoordinatorEmail, newPassword));
        Assert.Contains("Exam duty overview", await accepted.Content.ReadAsStringAsync());
    }

    private static string ReadToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "The form must contain an antiforgery token.");
        return match.Groups[1].Value;
    }

    private static FormUrlEncodedContent LoginForm(string token, string email, string password) => new(
    [
        new KeyValuePair<string, string>("Email", email),
        new KeyValuePair<string, string>("Password", password),
        new KeyValuePair<string, string>("RememberMe", "false"),
        new KeyValuePair<string, string>("__RequestVerificationToken", token)
    ]);
}
