using System.Text.Json.Nodes;
using Harness.Shared;
using Harness.Shared.Observability;
using Microsoft.Extensions.Logging;

namespace Harness.Core.NeuroCore;

public class FuzzyConditionEvaluator(LlmClient llm, ILogger<FuzzyConditionEvaluator> logger) : IProvideLogger
{
    public ILogger Logger => logger;

    [TraceSpan]
    public async Task<bool[]> EvaluateAsync(
        IEnumerable<string> conditions,
        BuffersView view,
        CancellationToken cancellationToken = default)
    {
        var prompt = new Dictionary<string, object?>
        {
            ["buffers"] = view.ToDictionary(),
            ["conditions"] = conditions.ToList()
        };

        const string systemPrompt =
            "You are given buffers (world state) and a list of conditions to be evaluated. "
            + "Determine if each conditions are satisfied. "
            + "Return ONLY a JSON array of boolean indicating if the condition holds in the original order of the conditions. "
            + "No extra text, no explanation.";

        var result = await llm.ChatJsonAsync(prompt, systemPrompt, cancellationToken);
        if (result is JsonArray array)
        {
            return array
                .Select(node => node?.GetValue<bool>() ?? false)
                .ToArray();
        }

        logger.LogWarning("Fuzzy condition evaluator returned a non-list payload.");
        return [];
    }
}