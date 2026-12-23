namespace ExamDuty.Core.Domain;

/// <summary>A stored message informing staff that a published roster changed.</summary>
public sealed class Notification
{
    public int Id { get; set; }
    public int StaffId { get; set; }
    public int RosterVersionId { get; set; }
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
    public Staff Staff { get; set; } = null!;
    public RosterVersion RosterVersion { get; set; } = null!;
}
