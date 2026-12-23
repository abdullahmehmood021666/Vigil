namespace ExamDuty.Core.Domain;

/// <summary>The editable allocation draft and version counter for an exam period.</summary>
public sealed class Roster
{
    public int Id { get; set; }
    public int ExamPeriodId { get; set; }
    public string Name { get; set; } = string.Empty;
    public RosterStatus Status { get; set; } = RosterStatus.Draft;
    public int CurrentVersion { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public ExamPeriod ExamPeriod { get; set; } = null!;
    public ICollection<DutyAssignment> DutyAssignments { get; } = new List<DutyAssignment>();
    public ICollection<RosterVersion> Versions { get; } = new List<RosterVersion>();
}
