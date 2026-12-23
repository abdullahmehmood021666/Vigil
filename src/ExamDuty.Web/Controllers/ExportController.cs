using System.Globalization;
using System.Text;
using ExamDuty.Core.Abstractions;
using ExamDuty.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Authorize(Policy = "ExamOperations")]
public sealed class ExportController(AppDbContext db) : Controller
{
    [HttpGet("export/by-{group}.csv")]
    public async Task<IActionResult> DownloadAsync(string group, CancellationToken cancellationToken)
    {
        if (group is not ("staff" or "date" or "room"))
        {
            return NotFound();
        }

        var duties = await db.PublishedDuties.AsNoTracking()
            .Where(item => item.RosterVersion.Roster.ExamPeriod.IsActive
                && item.RosterVersion.VersionNumber == item.RosterVersion.Roster.CurrentVersion)
            .Select(item => new SnapshotDuty(item.StaffId, item.StaffName, item.EmployeeNumber, item.CourseCode, item.CourseTitle,
                item.RoomName, item.Date, item.StartTime, item.EndTime, item.Hours))
            .ToListAsync(cancellationToken);
        var sorted = group switch
        {
            "staff" => duties.OrderBy(row => row.StaffName).ThenBy(row => row.Date).ThenBy(row => row.Starts),
            "room" => duties.OrderBy(row => row.Room).ThenBy(row => row.Date).ThenBy(row => row.Starts),
            _ => duties.OrderBy(row => row.Date).ThenBy(row => row.Starts).ThenBy(row => row.Room)
        };
        return File(EncodeDuties(sorted), "text/csv; charset=utf-8", $"vigil-by-{group}.csv");
    }

    internal static byte[] EncodeDuties(IEnumerable<SnapshotDuty> duties)
    {
        var csv = new StringBuilder("Staff,Employee number,Course code,Course title,Room,Date,Start,End,Hours\r\n");
        foreach (var row in duties)
        {
            csv.AppendJoin(',', Quote(row.StaffName), Quote(row.EmployeeNumber), Quote(row.CourseCode), Quote(row.CourseTitle),
                Quote(row.Room), row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                row.Starts.ToString("HH:mm", CultureInfo.InvariantCulture), row.Ends.ToString("HH:mm", CultureInfo.InvariantCulture),
                row.Hours.ToString("0.##", CultureInfo.InvariantCulture)).Append("\r\n");
        }
        return Encoding.UTF8.GetBytes(csv.ToString());
    }

    private static string Quote(string value)
    {
        var trimmed = value.TrimStart();
        if (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@')
        {
            value = "'" + value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
