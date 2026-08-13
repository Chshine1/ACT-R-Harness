using Harness.Abstractions;
using Harness.Abstractions.Actr;
using Harness.Abstractions.Modules;
using Harness.Core.Rules;
using Harness.Core.Utility;

namespace Harness.Core;

public class HarnessCore(
    IEnumerable<IModule> modules,
    INeuroCore neuroCore,
    RulesLoader rulesLoader,
    IProductionUtilityEvaluator utilityEvaluator,
    IUtilitySelector utilitySelector)
{
    private sealed class RuleState
    {
        public required string Id { get; init; }
        public required ProceduralCondition Condition { get; init; }
        public required NeuroAction Action { get; init; }
    }

    private readonly IReadOnlyCollection<IModule> _modules = modules.ToHashSet();

    private readonly Dictionary<string, RuleState> _rules = rulesLoader
        .LoadRules()
        .ToDictionary(
            pair => pair.Key,
            pair => new RuleState
            {
                Id = pair.Value.Id,
                Condition = pair.Value.Condition.Clone(),
                Action = pair.Value.Action.Clone()
            },
            StringComparer.Ordinal);

    private string? _lastRuleId;

    public async Task<StepResult> StepAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var conditions = _rules.Values
                .Select(rule => rule.Condition.Clone())
                .ToArray();
            if (conditions.Length == 0) return new StepResult(IsTerminal: true, StopReason: "no_rule_loaded");

            var satisfiedRuleIds = (await neuroCore.EvaluateConditionsAsync(conditions, cancellationToken)).ToArray();
            if (satisfiedRuleIds.Length == 0) return new StepResult(IsTerminal: true, StopReason: "no_applicable_rule");

            var ruleOperations = (
                await Task.WhenAll(
                    _rules
                        .Where(kvp => satisfiedRuleIds.Contains(kvp.Key))
                        .Select(kvp => Task.Run(async () => new KeyValuePair<string, IEnumerable<BufferOperation>>(
                            kvp.Value.Id,
                            await neuroCore.DecodeActionAsync(
                                kvp.Value.Action,
                                CancellationToken.None)), CancellationToken.None))
                )).ToDictionary();

            var utilities = utilityEvaluator.Evaluate(ruleOperations.ToDictionary());
            _lastRuleId = utilitySelector.SelectRuleByUtility(ruleOperations.Keys.Zip(utilities).ToDictionary());
            
            foreach (var operation in ruleOperations[_lastRuleId])
            {
                if (_modules.FirstOrDefault(m => m.ModuleId == operation.TargetModuleId) is not { } module)
                {
                    throw new InvalidOperationException(
                        $"No module registered for target '{operation.TargetModuleId}'.");
                }

                module.OperateBuffer(operation);
            }

            return new StepResult(IsTerminal: false, StopReason: "rule_executed");
        }
        catch (Exception)
        {
            return new StepResult(IsTerminal: true, StopReason: "error");
        }
    }
}