using Harness.Abstractions.Actr;

namespace Harness.Abstractions;

public interface INeuroCore
{
    Task<IReadOnlyList<string>> EvaluateConditionsAsync(
        IReadOnlyList<ProceduralCondition> conditions,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BufferOperation>> DecodeActionAsync(
        NeuroAction actionIntent,
        CancellationToken cancellationToken = default);
}