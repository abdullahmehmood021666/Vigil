using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Infrastructure.Services;
using ExamDuty.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using Xunit.Abstractions;

namespace ExamDuty.Tests.Integration;

public sealed class PublicationIntegrationTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Req", "FR-11")]
    [Trait("Req", "FR-12")]
    public async Task PublicationKeepsVersionOneAndNotifiesAffectedStaffAsync()
    {
        const string ownerEmail = "publication-owner@example.test";
        using var factory = new TestApplicationFactory { AdministratorEmail = ownerEmail };
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();
        var coordinator = new IntegrationCurrentUser();
        var allocation = new RosterAllocationService(db, coordinator);
        Assert.True((await allocation.GenerateAsync(false)).IsSuccess);
        var publish = new PublishService(db, coordinator, provider.GetRequiredService<IRealtimeNotifier>(),
            provider.GetRequiredService<ILogger<PublishService>>());

        var confirmation = await publish.PublishAsync(null, false, default);
        Assert.Equal("ConfirmVacancies", confirmation.Error?.Code);
        Assert.False(await db.RosterVersions.AnyAsync());

        using var coordinatorBrowser = factory.CreateClient();
        var signIn = await coordinatorBrowser.GetStringAsync("/account/login");
        using var coordinatorLogin = await coordinatorBrowser.PostAsync("/account/login", new FormUrlEncodedContent([
            new("Email", factory.CoordinatorEmail), new("Password", TestApplicationFactory.CoordinatorPassword),
            new("__RequestVerificationToken", ReadToken(signIn))]));
        Assert.Contains("Exam duty overview", await coordinatorLogin.Content.ReadAsStringAsync());
        using var ownerBrowser = factory.CreateClient();
        var ownerLogin = await ownerBrowser.GetStringAsync("/account/login?experience=admin");
        using var ownerResponse = await ownerBrowser.PostAsync("/account/login", new FormUrlEncodedContent([
            new("Email", ownerEmail), new("Password", TestApplicationFactory.CoordinatorPassword),
            new("__RequestVerificationToken", ReadToken(ownerLogin))]));
        Assert.Contains("System control", await ownerResponse.Content.ReadAsStringAsync());

        var publishingPage = await coordinatorBrowser.GetStringAsync("/versions");
        using var first = await coordinatorBrowser.PostAsync("/publish", new FormUrlEncodedContent([
            new("note", "Initial publication"), new("confirmVacancies", "true"), new("__RequestVerificationToken", ReadToken(publishingPage))]));
        Assert.Contains("Version 1 published.", await first.Content.ReadAsStringAsync());
        db.ChangeTracker.Clear();
        var original = (await publish.GetAsync(1, default)).Value!;
        Assert.Equal("PublishedRoster", (await allocation.GenerateAsync(false)).Error?.Code);

        var assignment = await db.DutyAssignments.AsNoTracking().OrderBy(item => item.Id)
            .FirstAsync(item => item.RoomSession.ExamSession.CourseCode == "SEN-311");
        var outgoing = await db.Staff.AsNoTracking().SingleAsync(item => item.Id == assignment.StaffId);
        var accounts = new StaffAccountService(db, provider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ExamDuty.Infrastructure.Identity.ApplicationUser>>(), coordinator);
        var login = await accounts.CreateAsync(outgoing.Id, TestApplicationFactory.CoordinatorPassword, default);
        Assert.True(login.IsSuccess, login.Error?.Message);

        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = await browser.GetStringAsync("/account/login");
        var token = ReadToken(html);
        using var signedIn = await browser.PostAsync("/account/login", new FormUrlEncodedContent([
            new("Email", outgoing.Email), new("Password", TestApplicationFactory.CoordinatorPassword),
            new("__RequestVerificationToken", token)]));
        Assert.Equal("/account/change-password", signedIn.Headers.Location?.OriginalString);
        const string personalPassword = "PersonalStaff!2026Fixture";
        using var passwordChanged = await browser.PostAsync("/account/change-password", new FormUrlEncodedContent([
            new("Current", TestApplicationFactory.CoordinatorPassword), new("New", personalPassword), new("Confirm", personalPassword),
            new("__RequestVerificationToken", ReadToken(await browser.GetStringAsync("/account/change-password")))]));
        Assert.Equal("/my-duties", passwordChanged.Headers.Location?.OriginalString);
        Assert.Contains("Published version 1", await browser.GetStringAsync("/my-duties"));
        var personalCsv = await browser.GetStringAsync("/my-duties/export.csv");
        Assert.Contains(outgoing.EmployeeNumber, personalCsv);
        Assert.All(personalCsv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1), row => Assert.Contains(outgoing.EmployeeNumber, row));
        using var forbidden = await browser.GetAsync("/history");
        Assert.Contains("access-denied", forbidden.Headers.Location?.OriginalString ?? "");
        using var others = await browser.GetAsync("/staff/2/duties");
        Assert.Contains("access-denied", others.Headers.Location?.OriginalString ?? "");
        using var deniedExport = await browser.GetAsync("/export/by-room.csv");
        Assert.Contains("access-denied", deniedExport.Headers.Location?.OriginalString ?? "");

        Assert.Contains("Clear search", await ownerBrowser.GetStringAsync("/system/users?search=missing"));
        var coordinatorOverview = await coordinatorBrowser.GetStringAsync("/dashboard");
        using var signedOut = await coordinatorBrowser.PostAsync("/account/logout", new FormUrlEncodedContent([
            new("__RequestVerificationToken", ReadToken(coordinatorOverview))]));
        Assert.Contains("Every exam", await signedOut.Content.ReadAsStringAsync());
        Assert.Contains("System control", await ownerBrowser.GetStringAsync("/system"));
        Assert.Contains("Published version 1", await browser.GetStringAsync("/my-duties"));

        var coordinatorSignIn = await coordinatorBrowser.GetStringAsync("/account/login?experience=coordinator");
        using var restoredCoordinator = await coordinatorBrowser.PostAsync("/account/login", new FormUrlEncodedContent([
            new("Email", factory.CoordinatorEmail), new("Password", TestApplicationFactory.CoordinatorPassword),
            new("__RequestVerificationToken", ReadToken(coordinatorSignIn))]));
        Assert.Contains("Exam duty overview", await restoredCoordinator.Content.ReadAsStringAsync());

        var cookie = Assert.Single(passwordChanged.Headers.GetValues("Set-Cookie"), item => item.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal));
        var wsClient = factory.Server.CreateWebSocketClient();
        wsClient.ConfigureRequest = request => request.Headers.Cookie = cookie.Split(';')[0];
        using var socket = await wsClient.ConnectAsync(new Uri("ws://localhost/hubs/duties"), default);
        using var handshakeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var requestBytes = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e");
        await socket.SendAsync(requestBytes.AsMemory(), WebSocketMessageType.Text, true, handshakeTimeout.Token);
        Assert.Contains("{}", await ReceiveAsync(socket, handshakeTimeout.Token));

        var workload = await coordinatorBrowser.GetStringAsync("/roster?tab=workload&search=" + Uri.EscapeDataString(outgoing.EmployeeNumber));
        Assert.Contains($"/roster/by-date?assignmentStaff={outgoing.Id}", workload);
        var filteredUrl = $"/roster/by-date?assignmentStaff={outgoing.Id}&workloadPage=1#assignment-heading";
        var publishedAssignments = await coordinatorBrowser.GetStringAsync(filteredUrl);
        Assert.Contains("Start a revision", publishedAssignments);
        Assert.DoesNotContain($"/roster/replace/{assignment.Id}", publishedAssignments);
        var revisions = await coordinatorBrowser.GetStringAsync("/versions?returnUrl=" + Uri.EscapeDataString(filteredUrl));
        using var startRevision = await coordinatorBrowser.PostAsync("/publish/revise", new FormUrlEncodedContent([
            new("returnUrl", filteredUrl), new("__RequestVerificationToken", ReadToken(revisions))]));
        Assert.Contains($"assignmentStaff={outgoing.Id}", startRevision.RequestMessage?.RequestUri?.Query ?? "");
        Assert.Contains($"/roster/replace/{assignment.Id}", await startRevision.Content.ReadAsStringAsync());
        db.ChangeTracker.Clear();
        var replacement = new ReplacementService(db, coordinator);
        var origin = $"originSort=room&originSearch=SEN-311&originPage=2&originStaff={outgoing.Id}&originWorkloadPage=1";
        var candidatesHtml = await coordinatorBrowser.GetStringAsync(
            $"/roster/replace/{assignment.Id}?{origin}&candidate=unmatched");
        Assert.Contains("0 matching candidates", candidatesHtml);
        Assert.Contains("/roster/by-room?search=SEN-311&amp;page=2", candidatesHtml);
        Assert.Contains($"assignmentStaff={outgoing.Id}", candidatesHtml);
        var options = await replacement.GetCandidatesAsync(assignment.Id, default);
        var eligible = options.Value!.Candidates.First(item => item.Violations.Count == 0);
        using var replace = await coordinatorBrowser.PostAsync($"/roster/replace/{assignment.Id}?{origin}", new FormUrlEncodedContent([
            new("staffId", eligible.StaffId.ToString()), new("__RequestVerificationToken", ReadToken(candidatesHtml))]));
        Assert.Contains($"assignmentStaff={outgoing.Id}", replace.RequestMessage?.RequestUri?.Query ?? "");
        db.ChangeTracker.Clear();
        Assert.Equal(eligible.StaffId, await db.DutyAssignments.Where(x => x.Id == assignment.Id).Select(x => x.StaffId).SingleAsync());
        var liveTimer = Stopwatch.StartNew();
        using var deliveryTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var second = await publish.PublishAsync(null, true, deliveryTimeout.Token);
        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal(2, second.Value);

        var frame = await ReceiveAsync(socket, deliveryTimeout.Token);
        while (!frame.Contains("DutiesRevised", StringComparison.Ordinal))
        {
            frame = await ReceiveAsync(socket, deliveryTimeout.Token);
        }
        liveTimer.Stop();
        output.WriteLine($"Publish to WebSocket notice (ms): {liveTimer.ElapsedMilliseconds}");
        Assert.True(liveTimer.Elapsed < TimeSpan.FromSeconds(2));
        Assert.Contains("version 2", frame);
        Assert.Equal(original.Duties.ToArray(), (await publish.GetAsync(1, default)).Value!.Duties.ToArray());
        var comparison = (await publish.CompareAsync(1, 2, default)).Value!;
        Assert.Equal(eligible.StaffId, Assert.Single(comparison.Added).StaffId);
        Assert.Equal(outgoing.Id, Assert.Single(comparison.Removed).StaffId);
        Assert.Equal(2, await db.Notifications.CountAsync());
        Assert.Contains("version 2", await browser.GetStringAsync("/my-duties"));
        Assert.Contains("Print command", await browser.GetStringAsync("/my-duties/print"));
        var csv = await coordinatorBrowser.GetStringAsync("/export/by-date.csv");
        Assert.Contains("\"SEN-311\"", csv);

        var period = await db.ExamPeriods.AsNoTracking().SingleAsync(x => x.IsActive);
        var roomCount = await db.RoomSessions.CountAsync(x => x.ExamSession.ExamPeriodId == period.Id);
        var dutyCount = await db.DutyAssignments.CountAsync(x => x.Roster.ExamPeriodId == period.Id);
        using var deniedPeriods = await browser.GetAsync("/exam-periods");
        Assert.Equal("/account/access-denied", deniedPeriods.Headers.Location?.AbsolutePath);
        Assert.Contains("Create new period", await ownerBrowser.GetStringAsync("/exam-periods"));

        var createPage = await coordinatorBrowser.GetStringAsync("/exam-periods?edit=0");
        Assert.Contains("name=\"Editor.Name\"", createPage);
        var originalHistory = $"/versions?periodId={period.Id}";
        var tokenForPeriods = ReadToken(createPage);
        using var createPeriod = await PostPeriodAsync("/exam-periods/0/save", new("Editor.Name", "Isolated new period"),
            new("Editor.StartDate", "2028-01-10"), new("Editor.EndDate", "2028-01-15"));
        Assert.Contains("Examination period created.", await createPeriod.Content.ReadAsStringAsync());
        var newPeriod = await db.ExamPeriods.AsNoTracking().SingleAsync(x => x.Name == "Isolated new period");
        Assert.False(newPeriod.IsActive);
        Assert.False(await db.ExamSessions.AnyAsync(x => x.ExamPeriodId == newPeriod.Id));

        using var editPeriod = await PostPeriodAsync($"/exam-periods/{newPeriod.Id}/save", new("Editor.Name", "Isolated revised period"),
            new("Editor.StartDate", "2028-01-10"), new("Editor.EndDate", "2028-01-16"));
        Assert.Contains("Isolated revised period", await editPeriod.Content.ReadAsStringAsync());
        using var activate = await PostPeriodAsync($"/exam-periods/{newPeriod.Id}/activate");
        Assert.Equal(newPeriod.Id, await db.ExamPeriods.Where(x => x.IsActive).Select(x => x.Id).SingleAsync());
        Assert.Contains("Isolated revised period", await coordinatorBrowser.GetStringAsync("/schedule"));
        var oldHistory = await coordinatorBrowser.GetStringAsync(originalHistory);
        Assert.Contains($"/versions/1?periodId={period.Id}", oldHistory);
        Assert.Contains($"/versions/2?periodId={period.Id}", oldHistory);
        Assert.DoesNotContain("Start revision</button>", oldHistory);
        Assert.Contains("Roster version 1", await coordinatorBrowser.GetStringAsync($"/versions/1?periodId={period.Id}"));
        Assert.Contains("Version 1 to version 2", await coordinatorBrowser.GetStringAsync($"/versions/compare?from=1&to=2&periodId={period.Id}"));

        using var archive = await PostPeriodAsync($"/exam-periods/{newPeriod.Id}/archive");
        Assert.False(await db.ExamPeriods.AnyAsync(x => x.IsActive));
        using var reactivate = await PostPeriodAsync($"/exam-periods/{period.Id}/activate");
        using var staleRevision = await PostPeriodAsync("/publish/revise", new KeyValuePair<string, string>("periodId", newPeriod.Id.ToString()));
        Assert.Contains("Publish a roster before starting a revision.", await staleRevision.Content.ReadAsStringAsync());
        using var reviseOriginal = await PostPeriodAsync("/publish/revise", new KeyValuePair<string, string>("periodId", period.Id.ToString()));
        Assert.Contains("Revision started.", await reviseOriginal.Content.ReadAsStringAsync());
        Assert.Equal(roomCount, await db.RoomSessions.CountAsync(x => x.ExamSession.ExamPeriodId == period.Id));
        Assert.Equal(dutyCount, await db.DutyAssignments.CountAsync(x => x.Roster.ExamPeriodId == period.Id));
        Assert.Equal(original.Duties.ToArray(), (await publish.GetAsync(1, default, period.Id)).Value!.Duties.ToArray());
        Assert.Equal(5, await db.AuditLogs.CountAsync(x => x.EntityType == "ExamPeriod"));

        Task<HttpResponseMessage> PostPeriodAsync(string url, params KeyValuePair<string, string>[] fields) =>
            coordinatorBrowser.PostAsync(url, new FormUrlEncodedContent([new("__RequestVerificationToken", tokenForPeriods), .. fields]));
    }

    private static string ReadToken(string html)
    {
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        return token;
    }

    private static async Task<string> ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        var received = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
        Assert.Equal(WebSocketMessageType.Text, received.MessageType);
        return Encoding.UTF8.GetString(buffer, 0, received.Count);
    }
}
