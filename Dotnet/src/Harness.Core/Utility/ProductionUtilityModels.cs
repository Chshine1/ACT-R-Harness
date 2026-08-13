using Harness.Abstractions.Actr;

namespace Harness.Core.Utility;

public sealed record ProductionUtilityResult(string RuleId, double TotalUtility);

public interface IProductionUtilityEvaluator
{
    IReadOnlyList<double> Evaluate(IDictionary<string, IEnumerable<BufferOperation>> ruleOperations);
}

public interface IUtilitySelector
{
    string SelectRuleByUtility(IDictionary<string, double> utilities);
}