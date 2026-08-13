using Harness.Shared.Configuration;
using Microsoft.Extensions.Options;

namespace Harness.Core.Utility;

public class UtilitySelector(IOptions<UtilityModelOptions> utilityOptions) : IUtilitySelector
{
    private readonly UtilityModelOptions _utilityOptions = utilityOptions.Value;
    private readonly Random _random = new();

    public string SelectRuleByUtility(IDictionary<string, double> utilities)
    {
        if (utilities.Count == 0)
        {
            throw new InvalidOperationException("No utility results were produced for applicable rules.");
        }

        if (_utilityOptions.UtilityTemperature <= 0)
        {
            return utilities
                .OrderByDescending(item => item.Value)
                .First()
                .Key;
        }

        var maxUtility = utilities.Max(item => item.Value);
        var weighted = utilities
            .Select(item => new
            {
                Result = item,
                Weight = Math.Exp((item.Value - maxUtility) / _utilityOptions.UtilityTemperature)
            })
            .ToList();
        var total = weighted.Sum(item => item.Weight);
        var sample = _random.NextDouble() * total;
        var cumulative = 0.0;

        foreach (var item in weighted)
        {
            cumulative += item.Weight;
            if (sample <= cumulative)
            {
                return item.Result.Key;
            }
        }

        return weighted[^1].Result.Key;
    }
}