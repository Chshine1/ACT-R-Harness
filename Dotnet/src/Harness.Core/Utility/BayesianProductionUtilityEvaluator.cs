using System.Globalization;
using Harness.Abstractions.Actr;
using Harness.Abstractions.Modules;
using Harness.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Harness.Core.Utility;

public sealed class BayesianProductionUtilityEvaluator : IProductionUtilityEvaluator
{
    private readonly IEnumerable<IModule> _modules;
    private readonly UtilityModelOptions _options;
    private readonly Random _random;

    public BayesianProductionUtilityEvaluator(IEnumerable<IModule> modules, IOptions<UtilityModelOptions> options)
    {
        _modules = modules;
        _options = options.Value;
        _random = new Random(_options.RandomSeed);
    }

    public IReadOnlyList<ProductionUtilityResult> Evaluate(IDictionary<string, IEnumerable<BufferOperation>> candidates, int coginitiveRound)
    {
        var baseState = UtilityState.FromBuffers(_modules.ToArray().Select(m => m.GetBufferState()), _options, coginitiveRound);
        var baselineEntropy = ProspectiveEntropy(baseState);

        return candidates
            .Select(candidate => EvaluateCandidate(candidate, baseState, baselineEntropy))
            .OrderByDescending(result => result.TotalUtility)
            .ThenBy(result => result.RuleId, StringComparer.Ordinal)
            .ToList();
    }

    private ProductionUtilityResult EvaluateCandidate(
        KeyValuePair<string,IEnumerable<BufferOperation>> candidate,
        UtilityState baseState,
        double baselineEntropy)
    {
        var ruleId = candidate.Key;
        var operations = candidate.Value.ToArray();
        var expectedEntropyAfter = ExpectedEntropyAfter(baseState, operations, ruleId);
        var jointGain = baselineEntropy - expectedEntropyAfter;
        var operationCosts = operations.Select(OperationCost).ToArray();
        var totalCost = operationCosts.Sum();

        return new ProductionUtilityResult(
            candidate.Key,
            jointGain - totalCost);
    }

    private double ExpectedEntropyAfter(
        UtilityState baseState,
        IReadOnlyList<BufferOperation> operations,
        string ruleId)
    {
        if (operations.Count == 0)
        {
            return ProspectiveEntropy(baseState);
        }

        var sampleCount = Math.Max(1, _options.MonteCarloSamples);
        var total = 0.0;

        for (var sample = 0; sample < sampleCount; sample++)
        {
            var state = baseState.Clone();
            foreach (var operation in operations)
            {
                ApplyOperationTransition(state, operation, ruleId, sample);
            }

            total += ProspectiveEntropy(state);
        }

        return total / sampleCount;
    }

    private double ProspectiveEntropy(UtilityState state)
    {
        var projected = state.Clone();
        projected.ProjectAccessibility(_options);

        var groups = projected.Evidence
            .GroupBy(evidence => evidence.CardId, StringComparer.Ordinal)
            .ToList();

        if (groups.Count == 0)
        {
            return state.PendingRequests.Sum(request => BinaryEntropy(0.5 * request.BindingProbability));
        }

        var total = 0.0;
        foreach (var cardGroup in groups)
        {
            var p = SemanticProbability(cardGroup, "P");
            var q = SemanticProbability(cardGroup, "Q");
            total += BinaryEntropy(ClampProbability(p * q));
        }

        total += projected.PendingRequests
            .Where(request => request.RemainingDelay <= _options.AnswerHorizon)
            .Sum(request => BinaryEntropy(0.5 * request.BindingProbability) * 0.25);

        return total;
    }

    private double SemanticProbability(IEnumerable<EvidenceTrace> evidence, string target)
    {
        var precision = _options.PriorPrecision;
        var eta = 0.0;

        foreach (var item in evidence.Where(item => item.SemanticTarget.Equals(target, StringComparison.OrdinalIgnoreCase)))
        {
            var accessibility = item.Accessibility();
            precision += accessibility * item.Precision;
            eta += accessibility * item.Precision * item.LogitObservation;
        }

        var variance = 1.0 / Math.Max(precision, 1e-9);
        var mean = eta / Math.Max(precision, 1e-9);
        return Sigmoid(mean / Math.Sqrt(1.0 + Math.PI * variance / 8.0));
    }

    private void ApplyOperationTransition(
        UtilityState state,
        BufferOperation operation,
        string ruleId,
        int sampleIndex)
    {
        var command = operation.Command;
        var plainParams = ProtobufDataConverter.ToPlainObjectMap(operation.Params);

        DecayVisualIfFocusMoves(state, command);

        if (IsGoalCommand(command))
        {
            foreach (var evidence in state.Evidence)
            {
                if (OperationMentionsEvidenceOrCard(plainParams, evidence) || IsInterpretiveRule(ruleId))
                {
                    evidence.ChannelAccessibility["intention"] = Math.Max(
                        evidence.ChannelAccessibility.GetValueOrDefault("intention"),
                        _options.GoalAccessibility);
                }
            }

            foreach (var pending in state.PendingRequests)
            {
                if (OperationMentions(plainParams, pending.Target) || IsRequestRecordingRule(ruleId))
                {
                    pending.BindingProbability = Math.Max(pending.BindingProbability, _options.RecordedBinding);
                }
            }

            if (IsInterpretiveRule(ruleId))
            {
                AddSemanticInterpretations(state, plainParams, operation.TargetModuleId, sampleIndex);
            }
        }

        if (command.Equals("retrieve_chunk", StringComparison.OrdinalIgnoreCase))
        {
            ApplyRetrievalTransition(state, plainParams, sampleIndex);
        }
        else if (IsMemoryCreateCommand(command))
        {
            foreach (var evidence in state.Evidence)
            {
                if (OperationMentionsEvidenceOrCard(plainParams, evidence) || IsConsolidationRule(ruleId))
                {
                    evidence.ChannelAccessibility["declarative"] = Math.Max(
                        evidence.ChannelAccessibility.GetValueOrDefault("declarative"),
                        0.8);
                }
            }
        }
        else if (command.Equals("flip_cards", StringComparison.OrdinalIgnoreCase))
        {
            ApplyFlipTransition(state, plainParams, sampleIndex);
        }
        else if (command.Equals("switch_focus", StringComparison.OrdinalIgnoreCase))
        {
            ApplyFocusTransition(state, plainParams, sampleIndex);
        }
        else if (IsObservationCommand(command) || IsExplorationRule(ruleId))
        {
            AddSemanticInterpretations(state, plainParams, operation.TargetModuleId, sampleIndex);
        }
    }

    private void ApplyRetrievalTransition(UtilityState state, IReadOnlyDictionary<string, object?> plainParams, int sampleIndex)
    {
        var cueText = FlattenText(plainParams);
        var candidates = state.MemoryChunks
            .Select(chunk => new
            {
                Chunk = chunk,
                Weight = Math.Exp((chunk.Activation + MatchScore(cueText, chunk.Content)) / Math.Max(_options.DeclarativeTemperature, 1e-6))
            })
            .ToList();

        if (candidates.Count == 0)
        {
            var target = string.IsNullOrWhiteSpace(cueText) ? "retrieval" : cueText;
            state.PendingRequests.Add(new PendingRequest(target,
                _options.UnrecordedBinding,
                1));
            return;
        }

        var selected = SampleWeighted(candidates, item => item.Weight);
        var retrievalProbability = Sigmoid((selected.Chunk.Activation - _options.DeclarativeThreshold) /
                                           Math.Max(_options.DeclarativeTemperature, 1e-6));
        var precision = _options.RetrievalPrecisionMin +
                        (_options.RetrievalPrecisionMax - _options.RetrievalPrecisionMin) * retrievalProbability;

        foreach (var evidenceId in selected.Chunk.ReferencedEvidenceIds)
        {
            var evidence = state.Evidence.FirstOrDefault(item => item.Id == evidenceId);
            evidence?.ChannelAccessibility["declarative"] = Math.Max(
                evidence.ChannelAccessibility.GetValueOrDefault("declarative"),
                retrievalProbability);
        }

        foreach (var generated in EvidenceExtractor.ExtractFromObject(
                     selected.Chunk.Content,
                     $"retrieval-{sampleIndex}",
                     precision,
                     channel: "declarative"))
        {
            state.Evidence.Add(generated);
        }
    }

    private void ApplyFlipTransition(UtilityState state, IReadOnlyDictionary<string, object?> plainParams, int sampleIndex)
    {
        var cardIds = EvidenceExtractor.ExtractCardIds(plainParams).DefaultIfEmpty($"flip-{sampleIndex}").ToList();
        foreach (var cardId in cardIds)
        {
            state.PendingRequests.Add(new PendingRequest(cardId,
                _options.UnrecordedBinding,
                1));

            AddObservationForCard(state, cardId, "back", sampleIndex, state.PendingRequests[^1].BindingProbability);
        }
    }

    private void ApplyFocusTransition(UtilityState state, IReadOnlyDictionary<string, object?> plainParams, int sampleIndex)
    {
        var cardIds = EvidenceExtractor.ExtractCardIds(plainParams).DefaultIfEmpty($"focus-{sampleIndex}").ToList();
        foreach (var cardId in cardIds)
        {
            AddObservationForCard(state, cardId, "unknown", sampleIndex, _options.RecordedBinding);
        }
    }

    private void AddSemanticInterpretations(
        UtilityState state,
        IReadOnlyDictionary<string, object?> plainParams,
        string source,
        int sampleIndex)
    {
        var extracted = EvidenceExtractor.ExtractFromObject(
            plainParams,
            $"{source}-{sampleIndex}",
            _options.SemanticPrecision,
            channel: "intention").ToList();

        if (extracted.Count > 0)
        {
            state.Evidence.AddRange(extracted);
            return;
        }

        var text = FlattenText(plainParams);
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var cardId = EvidenceExtractor.StableId(text);
        state.Evidence.Add(new EvidenceTrace(
            $"e-{source}-{state.Evidence.Count}-P",
            cardId,
            "P",
            NoisyLogit(0.5, sampleIndex),
            _options.SemanticPrecision,
            new Dictionary<string, double>(StringComparer.Ordinal) { ["intention"] = _options.GoalAccessibility }));
        state.Evidence.Add(new EvidenceTrace(
            $"e-{source}-{state.Evidence.Count}-Q",
            cardId,
            "Q",
            NoisyLogit(0.5, sampleIndex + 1),
            _options.SemanticPrecision,
            new Dictionary<string, double>(StringComparer.Ordinal) { ["intention"] = _options.GoalAccessibility }));
    }

    private void AddObservationForCard(
        UtilityState state,
        string cardId,
        string side,
        int sampleIndex,
        double bindingProbability)
    {
        var effectivePrecision = _options.SemanticPrecision * bindingProbability;
        state.Evidence.Add(new EvidenceTrace(
            $"e-{cardId}-{side}-P-{state.Evidence.Count}",
            cardId,
            "P",
            NoisyLogit(0.5, sampleIndex),
            effectivePrecision,
            new Dictionary<string, double>(StringComparer.Ordinal) { ["visual"] = 1.0 }));
        state.Evidence.Add(new EvidenceTrace(
            $"e-{cardId}-{side}-Q-{state.Evidence.Count}",
            cardId,
            "Q",
            NoisyLogit(0.5, sampleIndex + 1),
            effectivePrecision,
            new Dictionary<string, double>(StringComparer.Ordinal) { ["visual"] = 1.0 }));
    }

    private void DecayVisualIfFocusMoves(UtilityState state, string command)
    {
        if (!command.Equals("switch_focus", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var evidence in state.Evidence)
        {
            if (evidence.ChannelAccessibility.TryGetValue("visual", out var value))
            {
                evidence.ChannelAccessibility["visual"] = value * _options.VisualDecayAfterLeavingFocus;
            }
        }
    }

    private double OperationCost(BufferOperation operation)
    {
        var command = operation.Command;
        if (command.Equals("retrieve_chunk", StringComparison.OrdinalIgnoreCase))
        {
            return _options.RetrieveChunkCost;
        }

        if (IsMemoryCreateCommand(command))
        {
            return _options.CreateChunkCost;
        }

        if (IsGoalCommand(command))
        {
            return _options.ModifyGoalCost;
        }

        if (command.Equals("flip_cards", StringComparison.OrdinalIgnoreCase))
        {
            var count = Math.Max(1, EvidenceExtractor.ExtractCardIds(ProtobufDataConverter.ToPlainObjectMap(operation.Params)).Count());
            return _options.FlipCardsInitiationCost + count * _options.FlipCardsPerCardCost;
        }

        if (command.Equals("switch_focus", StringComparison.OrdinalIgnoreCase))
        {
            return _options.SwitchFocusCost;
        }

        if (command.Contains("interpret", StringComparison.OrdinalIgnoreCase)
            || command.Contains("infer", StringComparison.OrdinalIgnoreCase)
            || command.Contains("judge", StringComparison.OrdinalIgnoreCase))
        {
            return _options.SemanticInferenceCost;
        }

        return _options.DefaultOperationCost;
    }

    private static bool IsGoalCommand(string command) =>
        command.Contains("goal", StringComparison.OrdinalIgnoreCase)
        || command.Equals("modify_slot", StringComparison.OrdinalIgnoreCase)
        || command.Equals("push_subgoal", StringComparison.OrdinalIgnoreCase)
        || command.Equals("pop_goal", StringComparison.OrdinalIgnoreCase);

    private static bool IsMemoryCreateCommand(string command) =>
        command.Equals("create_chunk", StringComparison.OrdinalIgnoreCase)
        || command.Equals("add_chunk", StringComparison.OrdinalIgnoreCase);

    private static bool IsObservationCommand(string command) =>
        command.Contains("observe", StringComparison.OrdinalIgnoreCase)
        || command.Contains("read", StringComparison.OrdinalIgnoreCase)
        || command.Contains("inspect", StringComparison.OrdinalIgnoreCase);

    private static bool IsInterpretiveRule(string ruleId) =>
        ruleId.Contains("interpret", StringComparison.OrdinalIgnoreCase)
        || ruleId.Contains("judgment", StringComparison.OrdinalIgnoreCase);

    private static bool IsRequestRecordingRule(string ruleId) =>
        ruleId.Contains("exploration", StringComparison.OrdinalIgnoreCase)
        || ruleId.Contains("decompose", StringComparison.OrdinalIgnoreCase);

    private static bool IsConsolidationRule(string ruleId) =>
        ruleId.Contains("consolidate", StringComparison.OrdinalIgnoreCase);

    private static bool IsExplorationRule(string ruleId) =>
        ruleId.Contains("exploration", StringComparison.OrdinalIgnoreCase)
        || ruleId.Contains("coverage", StringComparison.OrdinalIgnoreCase);

    private static bool OperationMentionsEvidenceOrCard(IReadOnlyDictionary<string, object?> payload, EvidenceTrace evidence)
    {
        var text = FlattenText(payload);
        return text.Contains(evidence.Id, StringComparison.OrdinalIgnoreCase)
               || text.Contains(evidence.CardId, StringComparison.OrdinalIgnoreCase);
    }

    private static bool OperationMentions(IReadOnlyDictionary<string, object?> payload, string target) =>
        FlattenText(payload).Contains(target, StringComparison.OrdinalIgnoreCase);

    private double NoisyLogit(double probability, int sampleIndex)
    {
        var noise = NextGaussian(sampleIndex) / Math.Sqrt(Math.Max(_options.SemanticPrecision, 1e-9));
        return Logit(probability) + noise;
    }

    private double NextGaussian(int salt)
    {
        var u1 = Math.Max(_random.NextDouble(), 1e-9);
        var u2 = Math.Max(_random.NextDouble(), 1e-9);
        var value = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        return salt % 2 == 0 ? value : -value;
    }

    private static T SampleWeighted<T>(IReadOnlyList<T> items, Func<T, double> weightSelector)
    {
        var sum = items.Sum(weightSelector);
        if (sum <= 0)
        {
            return items[0];
        }

        var random = Random.Shared.NextDouble() * sum;
        var cumulative = 0.0;
        foreach (var item in items)
        {
            cumulative += weightSelector(item);
            if (random <= cumulative)
            {
                return item;
            }
        }

        return items[^1];
    }

    private static double MatchScore(string cue, string content)
    {
        var cueTerms = Tokenize(cue).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (cueTerms.Count == 0)
        {
            return 0.0;
        }

        var contentTerms = Tokenize(content).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cueTerms.Count(contentTerms.Contains) / (double)cueTerms.Count;
    }

    private static string[] Tokenize(string text) =>
        text.Split([' ', '\t', '\r', '\n', ',', '.', ':', ';', '/', '\\', '-', '_'], StringSplitOptions.RemoveEmptyEntries);

    private static string FlattenText(object? value)
    {
        return value switch
        {
            null => "",
            string text => text,
            bool boolean => boolean.ToString(),
            double number => number.ToString(CultureInfo.InvariantCulture),
            float number => number.ToString(CultureInfo.InvariantCulture),
            int number => number.ToString(CultureInfo.InvariantCulture),
            IReadOnlyDictionary<string, object?> map => string.Join(" ", map.Select(pair => $"{pair.Key} {FlattenText(pair.Value)}")),
            IDictionary<string, object?> map => FlattenText(new Dictionary<string, object?>(map, StringComparer.Ordinal)),
            IEnumerable<object?> list => string.Join(" ", list.Select(FlattenText)),
            _ => value.ToString() ?? ""
        };
    }

    private static double BinaryEntropy(double probability)
    {
        var p = ClampProbability(probability);
        return -p * Math.Log(p) - (1.0 - p) * Math.Log(1.0 - p);
    }

    private static double Sigmoid(double value) => 1.0 / (1.0 + Math.Exp(-value));

    private static double Logit(double value)
    {
        var p = ClampProbability(value);
        return Math.Log(p / (1.0 - p));
    }

    private static double ClampProbability(double value) => Math.Clamp(value, 1e-9, 1.0 - 1e-9);

    private sealed class UtilityState
    {
        public required int Round { get; init; }
        public required List<EvidenceTrace> Evidence { get; init; }
        public required List<PendingRequest> PendingRequests { get; init; }
        public required List<MemoryTrace> MemoryChunks { get; init; }

        public static UtilityState FromBuffers(
            IEnumerable<BufferState> buffers,
            UtilityModelOptions options,
            int round)
        {
            var state = new UtilityState
            {
                Round = round,
                Evidence = [],
                PendingRequests = [],
                MemoryChunks = []
            };

            foreach (var buffer in buffers)
            {
                var plain = ProtobufDataConverter.ToPlainObjectMap(buffer.Data);
                var channel = buffer.ModuleId switch
                {
                    "intention" => "intention",
                    "declarative_memory" => "declarative",
                    "visual" or "visual_array" or "perception&motor" => "visual",
                    _ => "buffer"
                };
                var precision = channel == "declarative" ? options.RetrievalPrecisionMin : options.SemanticPrecision;
                state.Evidence.AddRange(EvidenceExtractor.ExtractFromObject(
                    plain,
                    buffer.ModuleId,
                    precision,
                    channel));

                foreach (var chunk in EvidenceExtractor.ExtractMemoryTraces(plain))
                {
                    state.MemoryChunks.Add(chunk);
                }
            }

            return state;
        }

        public UtilityState Clone()
        {
            return new UtilityState
            {
                Round = Round,
                Evidence = Evidence.Select(item => item.Copy()).ToList(),
                PendingRequests = PendingRequests.Select(item => item.Copy()).ToList(),
                MemoryChunks = MemoryChunks.Select(item => item.Copy()).ToList()
            };
        }

        public void ProjectAccessibility(UtilityModelOptions options)
        {
            foreach (var evidence in Evidence)
            {
                if (evidence.ChannelAccessibility.TryGetValue("visual", out var visual))
                {
                    evidence.ChannelAccessibility["visual"] = visual * Math.Pow(options.VisualDecayAfterLeavingFocus, options.AnswerHorizon);
                }

                if (evidence.ChannelAccessibility.TryGetValue("intention", out var intention))
                {
                    evidence.ChannelAccessibility["intention"] = intention * Math.Pow(options.GoalAccessibility, options.AnswerHorizon);
                }
            }

            foreach (var request in PendingRequests)
            {
                request.RemainingDelay -= options.AnswerHorizon;
            }
        }
    }

    private sealed record EvidenceTrace(
        string Id,
        string CardId,
        string SemanticTarget,
        double LogitObservation,
        double Precision,
        Dictionary<string, double> ChannelAccessibility)
    {
        public double Accessibility()
        {
            var inaccessible = ChannelAccessibility.Values.Aggregate(1.0, (current, value) => current * (1.0 - Math.Clamp(value, 0.0, 1.0)));
            return 1.0 - inaccessible;
        }

        public EvidenceTrace Copy() => this with
        {
            ChannelAccessibility = new Dictionary<string, double>(ChannelAccessibility, StringComparer.Ordinal)
        };
    }

    private sealed record PendingRequest(
        string Target,
        double BindingProbability,
        int RemainingDelay)
    {
        public double BindingProbability { get; set; } = BindingProbability;
        public int RemainingDelay { get; set; } = RemainingDelay;

        public PendingRequest Copy() => this with { };
    }

    private sealed record MemoryTrace(
        string Content,
        IReadOnlyList<string> ReferencedEvidenceIds,
        double Activation)
    {
        public MemoryTrace Copy() => this with
        {
            ReferencedEvidenceIds = ReferencedEvidenceIds.ToList()
        };
    }

    private static class EvidenceExtractor
    {
        public static IEnumerable<EvidenceTrace> ExtractFromObject(
            object? value,
            string source,
            double defaultPrecision,
            string channel)
        {
            var traces = new List<EvidenceTrace>();
            Visit(value, source, defaultPrecision, channel, traces, path: "");
            return traces;
        }

        public static IEnumerable<string> ExtractCardIds(object? value)
        {
            var text = FlattenText(value);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var token in Tokenize(text))
            {
                if (token.Any(char.IsDigit))
                {
                    ids.Add(token);
                }
            }

            if (value is not IReadOnlyDictionary<string, object?> map) return ids;
            foreach (var key in new[] { "card", "card_id", "cardId", "coordinate", "coordinates", "position" })
            {
                if (map.TryGetValue(key, out var item))
                {
                    ids.Add(StableId(FlattenText(item)));
                }
            }

            return ids;
        }

        public static IEnumerable<MemoryTrace> ExtractMemoryTraces(object? value)
        {
            var traces = new List<MemoryTrace>();
            ExtractMemory(value, traces);
            return traces;
        }

        public static string StableId(string text)
        {
            var normalized = string.IsNullOrWhiteSpace(text) ? "unknown" : text.Trim();
            return normalized.Length <= 64 ? normalized : normalized[..64];
        }

        private static void Visit(
            object? value,
            string source,
            double defaultPrecision,
            string channel,
            ICollection<EvidenceTrace> traces,
            string path)
        {
            switch (value)
            {
                case IReadOnlyDictionary<string, object?> map:
                {
                    var text = FlattenText(map);
                    var cardId = TryGetAny(map, "card_id", "cardId", "card", "coordinate", "coordinates", "position") is { } card
                        ? StableId(FlattenText(card))
                        : "";
                    var target = TryGetAny(map, "semantic_target", "target", "condition") is { } targetValue
                        ? NormalizeTarget(FlattenText(targetValue))
                        : "";
                    var probability = TryGetProbability(map);
                    var precision = TryGetAny(map, "precision", "confidence") is { } precisionValue
                                    && double.TryParse(FlattenText(precisionValue), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedPrecision)
                        ? Math.Max(parsedPrecision, 1e-6)
                        : defaultPrecision;

                    if (!string.IsNullOrWhiteSpace(cardId) && probability is not null)
                    {
                        foreach (var semanticTarget in ExpandTargets(target, text))
                        {
                            traces.Add(new EvidenceTrace(
                                $"e-{source}-{path}-{traces.Count}-{semanticTarget}",
                                cardId,
                                semanticTarget,
                                Logit(probability.Value),
                                precision,
                                new Dictionary<string, double>(StringComparer.Ordinal) { [channel] = channel == "intention" ? 0.98 : 1.0 }));
                        }
                    }

                    foreach (var pair in map)
                    {
                        Visit(pair.Value, source, defaultPrecision, channel, traces, string.IsNullOrEmpty(path) ? pair.Key : $"{path}.{pair.Key}");
                    }

                    break;
                }
                case IEnumerable<object?> list:
                {
                    var index = 0;
                    foreach (var item in list)
                    {
                        Visit(item, source, defaultPrecision, channel, traces, $"{path}[{index++}]");
                    }

                    break;
                }
            }
        }

        private static void ExtractMemory(object? value, ICollection<MemoryTrace> traces)
        {
            switch (value)
            {
                case IReadOnlyDictionary<string, object?> map:
                {
                    var looksLikeChunk = map.ContainsKey("retrieved_chunk") || map.ContainsKey("chunk") || map.ContainsKey("slots");
                    if (looksLikeChunk)
                    {
                        var content = FlattenText(map);
                        var activation = TryGetAny(map, "activation", "creation_time") is { } activationValue
                                         && double.TryParse(FlattenText(activationValue), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                            ? parsed
                            : 0.0;
                        var evidenceIds = Tokenize(content)
                            .Where(token => token.StartsWith("e_", StringComparison.OrdinalIgnoreCase)
                                            || token.StartsWith("e-", StringComparison.OrdinalIgnoreCase))
                            .ToList();
                        traces.Add(new MemoryTrace(content, evidenceIds, activation));
                    }

                    foreach (var item in map.Values)
                    {
                        ExtractMemory(item, traces);
                    }

                    break;
                }
                case IEnumerable<object?> list:
                {
                    foreach (var item in list)
                    {
                        ExtractMemory(item, traces);
                    }

                    break;
                }
            }
        }

        private static IEnumerable<string> ExpandTargets(string target, string text)
        {
            if (target.Equals("P", StringComparison.OrdinalIgnoreCase)
                || target.Contains("front", StringComparison.OrdinalIgnoreCase))
            {
                yield return "P";
            }

            if (target.Equals("Q", StringComparison.OrdinalIgnoreCase)
                || target.Contains("back", StringComparison.OrdinalIgnoreCase))
            {
                yield return "Q";
            }

            if (target.Equals("P", StringComparison.OrdinalIgnoreCase)
                || target.Equals("Q", StringComparison.OrdinalIgnoreCase)
                || text.Contains("front", StringComparison.OrdinalIgnoreCase)
                || text.Contains("back", StringComparison.OrdinalIgnoreCase)) yield break;
            yield return "P";
            yield return "Q";
        }

        private static string NormalizeTarget(string target)
        {
            if (target.Contains('P', StringComparison.OrdinalIgnoreCase) || target.Contains("front", StringComparison.OrdinalIgnoreCase))
            {
                return "P";
            }

            if (target.Contains('Q', StringComparison.OrdinalIgnoreCase) || target.Contains("back", StringComparison.OrdinalIgnoreCase))
            {
                return "Q";
            }

            return target;
        }

        private static double? TryGetProbability(IReadOnlyDictionary<string, object?> map)
        {
            foreach (var key in new[] { "probability", "prob", "score", "confidence", "semantic_score", "p", "q" })
            {
                if (!map.TryGetValue(key, out var value)
                    || !double.TryParse(FlattenText(value), NumberStyles.Float, CultureInfo.InvariantCulture,
                        out var parsed)) continue;
                if (parsed is >= 0.0 and <= 1.0)
                {
                    return parsed;
                }
            }

            var text = FlattenText(map);
            if (text.Contains("strongly", StringComparison.OrdinalIgnoreCase)
                || text.Contains("violates", StringComparison.OrdinalIgnoreCase)
                || text.Contains("satisfies", StringComparison.OrdinalIgnoreCase))
            {
                return 0.85;
            }

            if (text.Contains("not", StringComparison.OrdinalIgnoreCase)
                || text.Contains("false", StringComparison.OrdinalIgnoreCase))
            {
                return 0.15;
            }

            return null;
        }

        private static object? TryGetAny(IReadOnlyDictionary<string, object?> map, params string[] keys)
        {
            foreach (var key in keys)
            {
                if (map.TryGetValue(key, out var value))
                {
                    return value;
                }
            }

            return null;
        }
    }
}
