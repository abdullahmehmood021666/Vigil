using ExamDuty.Core.Rules;

namespace ExamDuty.Core.Abstractions;

/// <summary>Explains which staff rules currently prevent filling a draft vacancy.</summary>
public interface IVacancyAnalysis
{
    Task<IReadOnlyDictionary<int, IReadOnlyDictionary<RuleCode, int>>> ExplainAsync(
        int periodId, int? rosterId, IReadOnlyList<int> vacantSlotIds, CancellationToken cancellationToken);
}
