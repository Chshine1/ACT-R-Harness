using Harness.Abstractions.Actr;
using Harness.Shared.Observability;
using Harness.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Harness.Core.NeuroCore;

public class ConditionEvaluator(
    SymbolicMatcher symbolicMatcher,
    FuzzyConditionEvaluator fuzzyConditionEvaluator,
    ILogger<ConditionEvaluator> logger)
    : IProvideLogger
{
    public ILogger Logger => logger;

    [TraceSpan]
    public async Task<IReadOnlyList<string>> EvaluateAsync(
        IReadOnlyList<ProceduralCondition> conditions,
        IReadOnlyList<BufferState> bufferStates,
        CancellationToken cancellationToken = default)
    {
        var view = new BuffersView(bufferStates);
        var satisfiedRuleIds = new List<string>();

        foreach (var condition in conditions)
        {
            var symbolicMatchedPlan = symbolicMatcher.Evaluate(
                ProtobufUtils.ToPlainObjectMap(condition.Condition),
                view);

            var holes = symbolicMatchedPlan.Holes.ToArray();

            if (holes.Length == 0 && symbolicMatchedPlan.Evaluator([]))
            {
                satisfiedRuleIds.Add(condition.RuleId);
                continue;
            }

            var fuzzyMatches = await fuzzyConditionEvaluator.EvaluateAsync(
                holes.Select(dict => (dict["semantic"] as string) ?? ""),
                view,
                cancellationToken);

            if (symbolicMatchedPlan.Evaluator(fuzzyMatches))
            {
                satisfiedRuleIds.Add(condition.RuleId);
            }
        }

        return satisfiedRuleIds;
    }
}