using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Identity;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Realtime;

public sealed class SignalRNotifier(IHubContext<DutyHub> hub, AppDbContext db) : IRealtimeNotifier
{
    public async Task NotifyAsync(int staffId, string message, CancellationToken cancellationToken)
    {
        var stamp = await (from staff in db.Staff.AsNoTracking()
                           join user in db.Users on staff.UserId equals user.Id
                           join membership in db.UserRoles on user.Id equals membership.UserId
                           join role in db.Roles on membership.RoleId equals role.Id
                           where staff.Id == staffId && staff.IsActive && role.Name == RoleNames.Staff
                               && (user.LockoutEnd == null || user.LockoutEnd <= DateTimeOffset.UtcNow)
                           select user.SecurityStamp).SingleOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrEmpty(stamp))
        {
            await hub.Clients.Group(DutyHub.Group(staffId, stamp)).SendAsync("DutiesRevised", message, cancellationToken);
        }
    }
}
