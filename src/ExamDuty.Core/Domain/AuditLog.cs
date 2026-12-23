namespace ExamDuty.Core.Domain;

/// <summary>An append-only record of a user action.</summary>
public sealed class AuditLog
{
    public int Id { get; init; }
    public DateTime Timestamp { get; init; }
    public string UserId { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public AuditAction Action { get; init; }
    public string EntityType { get; init; } = string.Empty;
    public int EntityId { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string? OldValue { get; init; }
    public string? NewValue { get; init; }
}
