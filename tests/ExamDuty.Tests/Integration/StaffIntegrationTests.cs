using System.Net;
using System.Text.RegularExpressions;
using ExamDuty.Tests.Support;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class StaffIntegrationTests
{
    [Fact]
    [Trait("Req", "FR-02")]
    public async Task AnonymousStaffRequest_RedirectsToSignInAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/staff");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/account/login", response.Headers.Location?.OriginalString);
    }

    [Fact]
    [Trait("Req", "FR-02")]
    public async Task CoordinatorCanCreateEditAndDeactivateStaffAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        await SignInAsync(client, factory.CoordinatorEmail);

        var createPage = await client.GetAsync("/staff/create");
        Assert.Equal(HttpStatusCode.OK, createPage.StatusCode);
        var createToken = ReadToken(await createPage.Content.ReadAsStringAsync());
        var employeeNumber = $"T-{Guid.NewGuid():N}"[..10];
        var email = $"{Guid.NewGuid():N}@example.test";
        var createResponse = await client.PostAsync("/staff/create", StaffForm(createToken, employeeNumber: employeeNumber, email: email));
        Assert.Equal(HttpStatusCode.Redirect, createResponse.StatusCode);

        var directory = await client.GetAsync($"/staff?search={Uri.EscapeDataString(employeeNumber)}");
        Assert.Equal(HttpStatusCode.OK, directory.StatusCode);
        var directoryHtml = await directory.Content.ReadAsStringAsync();
        Assert.Contains("Amina Example", directoryHtml);
        Assert.Contains(employeeNumber, directoryHtml);

        var editLink = Regex.Match(directoryHtml, """href="(?<url>/staff/(?<id>\d+)/edit\?[^"#]+)">Edit</a>""");
        Assert.True(editLink.Success, "Expected the edit link to retain the active search.");
        var editPath = WebUtility.HtmlDecode(editLink.Groups["url"].Value);
        Assert.Contains($"search={employeeNumber}", editPath);
        var staffId = editLink.Groups["id"].Value;
        var editToken = await GetAntiforgeryTokenAsync(client, editPath);
        using var edit = await client.PostAsync(editPath, StaffForm(editToken, "Amina Updated", employeeNumber, email));
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.Contains($"search={employeeNumber}", edit.Headers.Location?.OriginalString ?? "");
        Assert.Contains("Amina Updated", await client.GetStringAsync($"/staff?search={employeeNumber}"));
        using var deactivate = await client.PostAsync($"/staff/{staffId}/deactivate",
            new FormUrlEncodedContent([new("__RequestVerificationToken", editToken)]));
        Assert.Equal(HttpStatusCode.Redirect, deactivate.StatusCode);
        Assert.Contains("Inactive", await client.GetStringAsync($"/staff?search={employeeNumber}"));
    }

    [Fact]
    [Trait("Req", "FR-02")]
    public async Task DuplicateEmployeeNumberIsShownAsValidationErrorAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        await SignInAsync(client, factory.CoordinatorEmail);
        var token = await GetAntiforgeryTokenAsync(client, "/staff/create");
        var employeeNumber = $"T-{Guid.NewGuid():N}"[..10];
        var email = $"{Guid.NewGuid():N}@example.test";
        var firstResponse = await client.PostAsync("/staff/create", StaffForm(token, employeeNumber: employeeNumber, email: email));
        Assert.Equal(HttpStatusCode.Redirect, firstResponse.StatusCode);

        var duplicateResponse = await client.PostAsync(
            "/staff/create",
            StaffForm(token, "Another Person", employeeNumber, "another@example.test"));
        Assert.Equal(HttpStatusCode.OK, duplicateResponse.StatusCode);
        Assert.Contains("employee number is already in use", await duplicateResponse.Content.ReadAsStringAsync());
    }

    [Fact]
    [Trait("Req", "FR-03")]
    public async Task CoordinatorCanAddAndRemoveStaffUnavailabilityAsync()
    {
        using var factory = new TestApplicationFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        await SignInAsync(client, factory.CoordinatorEmail);

        var staffId = await GetFirstStaffIdAsync(client);
        var editPage = await client.GetAsync($"/staff/{staffId}/edit");
        Assert.Equal(HttpStatusCode.OK, editPage.StatusCode);
        var token = ReadToken(await editPage.Content.ReadAsStringAsync());
        using var addResponse = await client.PostAsync($"/staff/{staffId}/availability", new FormUrlEncodedContent(
        [
            new("Date", "2026-12-04"),
            new("StartTime", "09:00"),
            new("EndTime", "11:30"),
            new("Reason", "Department meeting"),
            new("__RequestVerificationToken", token)
        ]));
        Assert.Equal(HttpStatusCode.Redirect, addResponse.StatusCode);

        var savedPage = await client.GetAsync($"/staff/{staffId}/edit");
        var savedHtml = await savedPage.Content.ReadAsStringAsync();
        Assert.Contains("Department meeting", savedHtml);
        Assert.Contains("09:00–11:30", savedHtml);

        var idMatch = Regex.Match(savedHtml, $"/staff/{staffId}/availability/(\\d+)/remove");
        Assert.True(idMatch.Success, "The saved unavailable interval must have a remove action.");
        var savedToken = ReadToken(savedHtml);
        using var removeResponse = await client.PostAsync(
            $"/staff/{staffId}/availability/{idMatch.Groups[1].Value}/remove",
            new FormUrlEncodedContent([new("__RequestVerificationToken", savedToken)]));
        Assert.Equal(HttpStatusCode.Redirect, removeResponse.StatusCode);

        var removedPage = await client.GetAsync($"/staff/{staffId}/edit");
        Assert.DoesNotContain("Department meeting", await removedPage.Content.ReadAsStringAsync());
    }

    private static async Task SignInAsync(HttpClient client, string coordinatorEmail)
    {
        var token = await GetAntiforgeryTokenAsync(client, "/account/login");
        var response = await client.PostAsync("/account/login", new FormUrlEncodedContent(
        [
            new("Email", coordinatorEmail),
            new("Password", TestApplicationFactory.CoordinatorPassword),
            new("RememberMe", "false"),
            new("__RequestVerificationToken", token)
        ]));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static async Task<string> GetAntiforgeryTokenAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();
        return ReadToken(html);
    }

    private static async Task<string> GetFirstStaffIdAsync(HttpClient client)
    {
        var response = await client.GetAsync("/staff");
        var html = await response.Content.ReadAsStringAsync();
        var match = Regex.Match(html, "href=\"/staff/(\\d+)/edit\"");
        Assert.True(match.Success, "Expected the seeded staff directory to contain an edit link.");
        return match.Groups[1].Value;
    }

    private static string ReadToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "Expected an antiforgery token in the page.");
        return match.Groups[1].Value;
    }

    private static FormUrlEncodedContent StaffForm(
        string token,
        string name = "Amina Example",
        string employeeNumber = "T-1001",
        string email = "amina@example.test") => new(
    [
        new("FullName", name),
        new("EmployeeNumber", employeeNumber),
        new("Email", email),
        new("Designation", "Lecturer"),
        new("MaxTotalDuties", "12"),
        new("MaxDutiesPerDay", "2"),
        new("__RequestVerificationToken", token)
    ]);
}
