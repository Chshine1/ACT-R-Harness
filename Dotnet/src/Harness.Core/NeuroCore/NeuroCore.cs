using Harness.Abstractions;
using Harness.Abstractions.Actr;
using Harness.Abstractions.Modules;
using Harness.Shared.Observability;
using Microsoft.Extensions.Logging;

namespace Harness.Core.NeuroCore;

public class NeuroCore(
    ConditionEvaluator conditionEvaluator,
    ActionResolver actionResolver,
    IEnumerable<IModule> modules,
    ILogger<NeuroCore> logger)
    : INeuroCore, IProvideLogger
{
    private readonly IModule[] _modules = modules.ToArray();
    
    public ILogger Logger => logger;

    [TraceSpan]
    public async Task<IReadOnlyList<string>> EvaluateConditionsAsync(
        IReadOnlyList<ProceduralCondition> conditions,
        CancellationToken cancellationToken = default
    )
    {
        var states = _modules.Select(m => m.GetBufferState()).ToArray();
        return await conditionEvaluator.EvaluateAsync(conditions, states, cancellationToken);
    }

    [TraceSpan]
    public async Task<IReadOnlyList<BufferOperation>> DecodeActionAsync(
        NeuroAction actionIntent,
        CancellationToken cancellationToken = default
    )
    {
        var states = _modules.Select(m => m.GetBufferState()).ToArray();
        var schemas = _modules.Select(m => m.GetOperationSchema()).ToArray();
        return await actionResolver.DecodeActionAsync(actionIntent, states, schemas, cancellationToken);
    }
}
