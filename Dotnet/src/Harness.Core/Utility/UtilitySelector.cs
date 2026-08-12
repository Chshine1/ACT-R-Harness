using Harness.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Harness.Core.Utility;

public class UtilitySelector(IOptions<UtilityModelOptions> utilityOptions) : IUtilitySelector
{
    private readonly UtilityModelOptions _utilityOptions =  utilityOptions.Value;
    private readonly Random _random = new();

    public ProductionUtilityResult SelectByUtility(IReadOnlyList<ProductionUtilityResult> utilities)
    {
        if (utilities.Count == 0)
        {
            throw new InvalidOperationException("No utility results were produced for applicable rules.");
        }

        if (_utilityOptions.ProductionTemperature <= 0)
        {
            return utilities
                .OrderByDescending(item => item.TotalUtility)
                .ThenBy(item => item.RuleId, StringComparer.Ordinal)
                .First();
        }

        var maxUtility = utilities.Max(item => item.TotalUtility);
        var weighted = utilities
            .Select(item => new
            {
                Result = item,
                Weight = Math.Exp((item.TotalUtility - maxUtility) / utilityOptions.Value.ProductionTemperature)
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
                return item.Result;
            }
        }

        return weighted[^1].Result;
    }
}