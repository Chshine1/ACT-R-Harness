using Harness.Abstractions.Actr;

namespace Harness.Abstractions;

public interface IProceduralMemory
{
    IReadOnlyList<ProceduralCondition> GetAllConditions();
    Task<IEnumerable<BufferOperation>> SelectRule(IReadOnlyList<string> satisfiedRuleIds, int cognitiveRound);
}
