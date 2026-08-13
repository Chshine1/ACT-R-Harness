using JetBrains.Annotations;

namespace Harness.Shared.Configuration;

[UsedImplicitly(ImplicitUseKindFlags.Assign, ImplicitUseTargetFlags.Members)]
public class ProceduralMemoryOptions
{
    public const string Section = "ProceduralMemory";

    public required string RulesPath { get; init; }
}