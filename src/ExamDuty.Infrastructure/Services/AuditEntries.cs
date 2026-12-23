using System.Text.Json;
using ExamDuty.Core.Abstractions;
using ExamDuty.Core.Domain;

namespace ExamDuty.Infrastructure.Services;

internal static class AuditEntries
{
    internal static AuditLog Create(ICurrentUser user, AuditAction action, string entity, int id, string summary, object? before = null, object? after = null) =>
        new()
        {
            Timestamp = DateTime.UtcNow,
            UserId = user.Id,
            UserName = user.Name[..Math.Min(user.Name.Length, 100)],
            Action = action,
            EntityType = entity,
            EntityId = id,
            Summary = summary,
            OldValue = before is null ? null : JsonSerializer.Serialize(before),
            NewValue = after is null ? null : JsonSerializer.Serialize(after)
        };
}
