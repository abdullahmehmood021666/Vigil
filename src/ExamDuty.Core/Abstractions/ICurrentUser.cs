namespace ExamDuty.Core.Abstractions;

/// <summary>Provides the current request user's identity and coordinator permission.</summary>
public interface ICurrentUser
{
    string Id { get; }

    string Name { get; }

    bool IsCoordinator { get; }
    bool IsSuperAdministrator => false;
    bool CanManageExams => IsCoordinator || IsSuperAdministrator;
}
