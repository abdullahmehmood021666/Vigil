namespace ExamDuty.Core.Domain;

/// <summary>Immutable publication metadata for one numbered roster version.</summary>
public sealed class RosterVersion
{
    public int Id { get; init; }
    public int RosterId { get; init; }
    public int VersionNumber { get; init; }
    public string PublishedByUserId { get; init; } = string.Empty;
    public string PublishedByName { get; init; } = string.Empty;
    public DateTime PublishedAt { get; init; }
    public string? Note { get; init; }
    public int DutyCount { get; init; }
    public int VacancyCount { get; init; }
    public Roster Roster { get; init; } = null!;
    public ICollection<PublishedDuty> Duties { get; } = new List<PublishedDuty>();
}
