using System.Security.Claims;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ExamDuty.Web.Realtime;

[Authorize(Roles = RoleNames.Staff)]
public sealed class DutyHub(AppDbContext db, IOptions<IdentityOptions> options) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        var stamp = Context.User?.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType);
        var staffId = await db.Staff.AsNoTracking().Where(item => item.IsActive && item.UserId == userId)
            .Select(item => (int?)item.Id).SingleOrDefaultAsync(Context.ConnectionAborted);
        if (staffId is null || string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(stamp))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Group(staffId.Value, stamp), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    internal static string Group(int staffId, string stamp) => $"staff:{staffId}:{stamp}";
}
