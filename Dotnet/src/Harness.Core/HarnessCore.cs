using Harness.Abstractions;
using Harness.Abstractions.Modules;
using Harness.Shared.Observability;
using Microsoft.Extensions.Logging;

namespace Harness.Core;

public class HarnessCore(
    IEnumerable<IModule> modules,
    IProceduralMemory proceduralMemory,
    INeuroCore neuroCore,
    ILogger<HarnessCore> logger)
    : IProvideLogger
{
    private readonly IReadOnlyCollection<IModule> _modules = modules.ToHashSet();
    private int _round;

    public ILogger Logger => logger;

    public async Task<StepResult> StepAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var conditions = proceduralMemory.GetAllConditions();

            if (conditions.Count == 0)
            {
                return new StepResult(IsTerminal: true, StopReason: "no_rule_loaded");
            }

            var satisfiedRuleIds = (await neuroCore.EvaluateConditionsAsync(conditions, cancellationToken)).ToArray();

            if (satisfiedRuleIds.Length == 0)
            {
                return new StepResult(IsTerminal: true, StopReason: "no_applicable_rule");
            }

            foreach (var operation in await proceduralMemory.SelectRule(satisfiedRuleIds, _round))
            {
                if (_modules.FirstOrDefault(m => m.ModuleId == operation.TargetModuleId) is not { } module)
                {
                    throw new InvalidOperationException(
                        $"No module registered for target '{operation.TargetModuleId}'.");
                }

                module.OperateBuffer(operation);
            }

            _round++;
            return new StepResult(IsTerminal: false, StopReason: "rule_executed");
        }
        catch (Exception)
        {
            return new StepResult(IsTerminal: true, StopReason: "error");
        }
    }
}