using Harness.Abstractions;
using Harness.Abstractions.Actr;
using Harness.Core.Configuration;
using Harness.Core.Rules;
using Harness.Core.Utility;
using Harness.Shared.Observability;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Harness.Core;

public class ProceduralMemory : IProceduralMemory, IProvideLogger
{
    private sealed class RuleState
    {
        public required string Id { get; init; }
        public required ProceduralCondition Condition { get; init; }
        public required NeuroAction Action { get; init; }
        public required double Utility { get; set; }
    }

    private readonly Dictionary<string, RuleState> _rules;
    private readonly INeuroCore _neuroCore;
    private readonly IProductionUtilityEvaluator _utilityEvaluator;
    private readonly IUtilitySelector _utilitySelector;
    private readonly ILogger<ProceduralMemory> _logger;
    private readonly double _learningRate;
    private string? _lastRuleId;

    public ProceduralMemory(
        RulesLoader rulesLoader,
        IOptions<ProceduralMemoryOptions> options,
        IClock clock,
        INeuroCore neuroCore,
        IProductionUtilityEvaluator utilityEvaluator,
        IUtilitySelector utilitySelector,
        ILogger<ProceduralMemory> logger)
    {
        _neuroCore = neuroCore;
        _utilityEvaluator = utilityEvaluator;
        _utilitySelector = utilitySelector;
        _logger = logger;
        _learningRate = options.Value.LearningRate;
        _rules = rulesLoader.LoadRules().ToDictionary(
            pair => pair.Key,
            pair => new RuleState
            {
                Id = pair.Value.Id,
                Condition = pair.Value.Condition.Clone(),
                Action = pair.Value.Action.Clone(),
                Utility = pair.Value.Utility
            },
            StringComparer.Ordinal);

        clock.OnTickAsync += (reward, ct) =>
        {
            if (!reward.Training)
            {
                return Task.CompletedTask;
            }

            return _lastRuleId == null ? throw new InvalidOperationException() : LearnUtilityAsync(reward.Reward, ct);
        };
    }

    public ILogger Logger => _logger;

    [TraceSpan]
    public IReadOnlyList<ProceduralCondition> GetAllConditions()
    {
        return _rules.Values
            .Select(rule => rule.Condition.Clone())
            .ToList();
    }

    public async Task<IEnumerable<BufferOperation>> SelectRule(IReadOnlyList<string> satisfiedRuleIds,
        int cognitiveRound)
    {
        var candidates = await Task.WhenAll(
            _rules
                .Where(kvp => satisfiedRuleIds.Contains(kvp.Key))
                .Select(kvp => Task.Run(async () => new KeyValuePair<string, IEnumerable<BufferOperation>>(
                    kvp.Value.Id,
                    await _neuroCore.DecodeActionAsync(
                        kvp.Value.Action,
                        CancellationToken.None)), CancellationToken.None))
        );

        var utilities = _utilityEvaluator.Evaluate(candidates.ToDictionary(), cognitiveRound);
        var selected = _utilitySelector.SelectByUtility(utilities);
        _lastRuleId = selected.RuleId;
        return candidates.Where(kvp => kvp.Key == selected.RuleId).Select(kvp => kvp.Value).First();
    }

    [TraceSpan]
    private async Task LearnUtilityAsync(float reward, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_lastRuleId is null || !_rules.TryGetValue(_lastRuleId, out var rule))
        {
            return;
        }

        rule.Utility += _learningRate * (reward - rule.Utility);
        await Task.CompletedTask;
    }
}