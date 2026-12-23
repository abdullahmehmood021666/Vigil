using System.Net;
using System.Text.RegularExpressions;
using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ExamDuty.Tests.Integration;

public sealed class RoomImportIntegrationTests
{
    [Fact]
    public async Task Coordinator_PreviewsNewBuildingAndImportsOnlyAfterRevalidationAsync()
    {
        using var factory = new TestApplicationFactory();
        using var browser = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var campus = new CampusService(db, new IntegrationCurrentUser());
        var building = await campus.SaveBuildingAsync(new BuildingInput(0, "NEW", "New academic block", 101, 319), default);
        Assert.True(building.IsSuccess, building.Error?.Message);

        using var login = await browser.PostAsync("/account/login", new FormUrlEncodedContent([
            new("Email", factory.CoordinatorEmail), new("Password", TestApplicationFactory.CoordinatorPassword),
            new("__RequestVerificationToken", Input(await browser.GetStringAsync("/account/login?experience=coordinator"), "__RequestVerificationToken"))]));
        Assert.Equal("/dashboard", login.RequestMessage?.RequestUri?.AbsolutePath);
        foreach (var route in new[] { "/campus", "/campus/allocation" })
        {
            var html = await browser.GetStringAsync(route + "?block=NEW&level=8");
            Assert.Contains("No rooms are configured in this building yet.", html);
            Assert.Contains("value=\"0\" selected=\"selected\"", html);
            Assert.Contains("Floor 2", html);
        }
        using var denied = await browser.GetAsync("/campus/grid");
        Assert.Equal("/account/access-denied", denied.RequestMessage?.RequestUri?.AbsolutePath);
        Assert.Contains("buildingCode", await browser.GetStringAsync("/samples/rooms.json"));

        var roomCount = await db.Rooms.CountAsync();
        const string valid = """{"code":"NEW207","buildingCode":"NEW","roomType":"Classroom","normalCapacity":40,"examCapacity":20,"isShared":true,"active":false,"isSynthetic":true}""";
        var numeric = $$"""{"code":"NEW301","buildingId":{{building.Value}},"roomType":"Lab","normalCapacity":18,"examCapacity":12,"isShared":true,"active":true}""";
        var malformed = await PreviewAsync("[");
        Assert.Contains("valid JSON array", malformed);
        var invalid = await PreviewAsync($"[{valid},{valid},{{\"code\":\"BAD101\",\"buildingCode\":\"BAD\",\"roomType\":\"Lab\",\"normalCapacity\":12,\"examCapacity\":13,\"isShared\":true}}]");
        Assert.Contains("Duplicate room code in this file.", invalid);
        Assert.Contains("Choose an existing building by code or ID.", invalid);
        Assert.Contains("cannot exceed normal seats", invalid);
        Assert.DoesNotContain("Confirm import</button>", invalid);

        var preview = await PreviewAsync($"[{valid},{numeric}]");
        Assert.Contains("Review room import", preview);
        Assert.Contains("2 total", preview);
        Assert.Contains("2 valid", preview);
        Assert.Contains("Inactive", preview);
        Assert.Contains("Synthetic", preview);
        Assert.Contains("Floor 2", preview);
        Assert.Contains("Cancel</a>", preview);
        await browser.GetStringAsync("/campus");
        Assert.Equal(roomCount, await db.Rooms.CountAsync());

        using var retry = await ConfirmAsync(preview);
        Assert.Contains("Imported 2 rooms.", await retry.Content.ReadAsStringAsync());
        Assert.Equal(roomCount + 2, await db.Rooms.CountAsync());
        Assert.False((await db.Rooms.AsNoTracking().SingleAsync(room => room.Name == "NEW207")).IsActive);
        Assert.True((await db.Rooms.AsNoTracking().SingleAsync(room => room.Name == "NEW301")).IsActive);
        using var stale = await ConfirmAsync(preview);
        Assert.Contains("This room code already exists.", await stale.Content.ReadAsStringAsync());
        Assert.Equal(roomCount + 2, await db.Rooms.CountAsync());
        using var missing = await browser.PostAsync("/campus/rooms/import/confirm", new FormUrlEncodedContent([
            new("__RequestVerificationToken", Input(preview, "__RequestVerificationToken")), new("previewToken", "invalid")]));
        Assert.Contains("preview is unavailable or expired", await missing.Content.ReadAsStringAsync());
        Assert.Equal(roomCount + 2, await db.Rooms.CountAsync());

        async Task<string> PreviewAsync(string json)
        {
            using var data = new MultipartFormDataContent();
            data.Add(new StringContent(json), "file", "rooms.json");
            data.Add(new StringContent(Input(await browser.GetStringAsync("/campus"), "__RequestVerificationToken")), "__RequestVerificationToken");
            using var response = await browser.PostAsync("/campus/rooms/import", data);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        Task<HttpResponseMessage> ConfirmAsync(string html) => browser.PostAsync("/campus/rooms/import/confirm", new FormUrlEncodedContent([
            new("__RequestVerificationToken", Input(html, "__RequestVerificationToken")), new("previewToken", Input(html, "previewToken"))]));
    }

    private static string Input(string html, string name)
    {
        var value = Regex.Match(html, $"name=\"{name}\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(value);
        return WebUtility.HtmlDecode(value);
    }
}
