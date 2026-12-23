namespace ExamDuty.Core.Domain;

/// <summary>Describes an auditable change to roster data.</summary>
public enum AuditAction
{
    StaffCreated,
    StaffUpdated,
    StaffDeactivated,
    SessionChanged,
    AllocationGenerated,
    DutyReplaced,
    RosterPublished,
    RosterRevisionStarted,
    SystemAccountCreated,
    SystemAccountChanged,
    AcademicChanged,
    CampusChanged,
    TimetableImported
}
