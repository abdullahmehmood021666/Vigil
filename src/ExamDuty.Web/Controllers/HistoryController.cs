using ExamDuty.Core.Domain;
using ExamDuty.Infrastructure.Persistence;
using ExamDuty.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ExamDuty.Web.Controllers;

[Authorize(Policy = "ExamOperations")]
public sealed class HistoryController(AppDbContext db) : Controller
{
    [HttpGet("history")]
    public Task<IActionResult> OperationsAsync(AuditAction? action, DateOnly? date, int page, string? search, CancellationToken ct) =>
        ReadAsync(action, date, page, search, false, ct);

    [HttpGet("system/audit"), Authorize(Policy = "SystemAdministration")]
    public Task<IActionResult> SystemAsync(AuditAction? action, DateOnly? date, int page, string? search, CancellationToken ct) =>
        ReadAsync(action, date, page, search, true, ct);

    private async Task<IActionResult> ReadAsync(AuditAction? action, DateOnly? date, int page, string? search, bool system, CancellationToken cancellationToken)
    {
        var query = db.AuditLogs.AsNoTracking();
        if (!system && !User.IsInRole("SuperAdministrator"))
        {
            query = query.Where(item => item.Action != AuditAction.SystemAccountCreated && item.Action != AuditAction.SystemAccountChanged);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            search = search.Trim();
            query = query.Where(item => item.Summary.Contains(search) || item.UserName.Contains(search) || item.EntityType.Contains(search));
        }
        ViewData["FullAudit"] = system;
        ViewData["Search"] = search;
        if (action.HasValue)
        {
            query = query.Where(item => item.Action == action);
        }
        if (date.HasValue && date.Value.Year is > 1 and < 9999)
        {
            var start = date.Value.ToDateTime(TimeOnly.MinValue).AddHours(-5);
            var end = start.AddDays(1);
            query = query.Where(item => item.Timestamp >= start && item.Timestamp < end);
        }

        const int pageSize = 20;
        var total = await query.CountAsync(cancellationToken);
        page = Math.Clamp(page, 1, Math.Max(1, (total + pageSize - 1) / pageSize));
        var rows = await query.OrderByDescending(item => item.Timestamp).ThenByDescending(item => item.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(item => new HistoryRow(item.Timestamp, item.UserName, item.Action,
                item.Summary, item.OldValue, item.NewValue)).ToListAsync(cancellationToken);
        return View("Index", new HistoryPage(rows, page, page * pageSize < total, action, date));
    }
}
