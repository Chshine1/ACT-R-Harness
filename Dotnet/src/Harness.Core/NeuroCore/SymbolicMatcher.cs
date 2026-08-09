namespace Harness.Core.NeuroCore;

public readonly struct EvaluatePlan
{
    public required IEnumerable<IReadOnlyDictionary<string, object?>> Holes { get; init; }
    public required Func<IEnumerable<bool>, bool> Evaluator { get; init; }
}

public class SymbolicMatcher
{
    public EvaluatePlan Evaluate(IReadOnlyDictionary<string, object?> conditionNode, BuffersView view)
    {
        if (!conditionNode.TryGetValue("type", out var typeValue) || typeValue is not string type)
        {
            throw new ArgumentException("Condition node must be assigned a type string", nameof(conditionNode));
        }

        return type switch
        {
            "and" or "or" => BuildAndOrPlan(type, conditionNode, view),
            "not" => BuildNotPlan(conditionNode, view),
            "equals" => BuildLeafPlan(() =>
                conditionNode.TryGetValue("slot", out var slotValue)
                && slotValue is string slot
                && conditionNode.TryGetValue("value", out var expectedValue)
                && Equals(view.Get(slot), expectedValue)),
            "exist" => BuildLeafPlan(() =>
                conditionNode.TryGetValue("slot", out var existsSlotValue)
                && existsSlotValue is string existsSlot
                && view.Get(existsSlot) is not null),
            _ => BuildUnknownPlan(conditionNode)
        };
    }

    private static EvaluatePlan BuildLeafPlan(Func<bool> evaluator)
    {
        var result = evaluator();
        return new EvaluatePlan
        {
            Holes = [],
            Evaluator = _ => result
        };
    }

    private EvaluatePlan BuildNotPlan(IReadOnlyDictionary<string, object?> node, BuffersView view)
    {
        if (!node.TryGetValue("condition", out var nested) ||
            nested is not IReadOnlyDictionary<string, object?> nestedMap)
        {
            throw new ArgumentException("Not node does not have a condition operand", nameof(node));
        }

        var child = Evaluate(nestedMap, view);
        var holes = child.Holes.ToArray();
        return new EvaluatePlan
        {
            Holes = holes,
            Evaluator = results => !child.Evaluator(results)
        };

    }

    private EvaluatePlan BuildAndOrPlan(string type, IReadOnlyDictionary<string, object?> node, BuffersView view)
    {
        var subNodes = EnumerateConditions(node, "conditions").ToList();

        if (subNodes.Count == 0)
        {
            var constant = type == "and";
            return new EvaluatePlan
            {
                Holes = [],
                Evaluator = _ => constant
            };
        }

        var childPlans = new List<(EvaluatePlan plan, int holeCount)>();
        var allHoles = new List<IReadOnlyDictionary<string, object?>>();

        foreach (var sub in subNodes)
        {
            var childPlan = Evaluate(sub, view);
            var childHoles = childPlan.Holes.ToArray();
            allHoles.AddRange(childHoles);
            childPlans.Add((childPlan with { Holes = childHoles }, childHoles.Length));
        }

        return new EvaluatePlan
        {
            Holes = allHoles,
            Evaluator = results =>
            {
                var list = results.ToList();
                var index = 0;
                var childResults = new List<bool>(childPlans.Count);

                foreach (var (plan, holeCount) in childPlans)
                {
                    var slice = list.GetRange(index, holeCount);
                    var res = plan.Evaluator(slice);
                    childResults.Add(res);
                    index += holeCount;
                }

                return type == "and"
                    ? childResults.All(r => r)
                    : childResults.Any(r => r);
            }
        };
    }

    private static EvaluatePlan BuildUnknownPlan(IReadOnlyDictionary<string, object?> node)
    {
        return new EvaluatePlan
        {
            Holes = [node],
            Evaluator = results => results.FirstOrDefault()
        };
    }

    private static IEnumerable<IReadOnlyDictionary<string, object?>> EnumerateConditions(
        IReadOnlyDictionary<string, object?> node,
        string key)
    {
        if (!node.TryGetValue(key, out var value) || value is not IEnumerable<object?> items)
        {
            return [];
        }

        return items.OfType<IReadOnlyDictionary<string, object?>>();
    }
}