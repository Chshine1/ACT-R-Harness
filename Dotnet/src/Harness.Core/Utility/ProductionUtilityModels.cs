using Harness.Abstractions.Actr;

namespace Harness.Core.Utility;

public sealed record ProductionUtilityResult(string RuleId, double TotalUtility);

public interface IProductionUtilityEvaluator
{
    IReadOnlyList<ProductionUtilityResult> Evaluate(IDictionary<string, IEnumerable<BufferOperation>> candidates,
        int cognitiveRound);
}

public interface IUtilitySelector
{
    ProductionUtilityResult SelectByUtility(IReadOnlyList<ProductionUtilityResult> utilities);
}