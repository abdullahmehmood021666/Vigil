using ExamDuty.Core.Domain;

namespace ExamDuty.Web.ViewModels;

public sealed record HistoryPage(IReadOnlyList<HistoryRow> Rows, int Page, bool HasNext, AuditAction? Action, DateOnly? Date);
public sealed record HistoryRow(DateTime Timestamp, string Actor, AuditAction Action, string Summary, string? Before, string? After);
