using JetBrains.Annotations;

namespace Harness.Core.Configuration;

[UsedImplicitly(ImplicitUseKindFlags.Assign, ImplicitUseTargetFlags.Members)]
public class UtilityModelOptions
{
    public const string Section = "UtilityModel";

    public int AnswerHorizon { get; init; } = 3;
    public int MonteCarloSamples { get; init; } = 16;
    public double VisualDecayAfterLeavingFocus { get; init; } = 0.05;
    public double GoalAccessibility { get; init; } = 0.98;
    public double DeclarativeTemperature { get; init; } = 0.5;
    public double DeclarativeThreshold { get; init; } = 0.0;
    public double UnrecordedBinding { get; init; } = 0.40;
    public double RecordedBinding { get; init; } = 0.98;
    public double LatencyDiscount { get; init; } = 0.95;
    public double ProductionTemperature { get; init; } = 0.0;
    public double PriorPrecision { get; init; } = 1.0;
    public double SemanticPrecision { get; init; } = 8.0;
    public double RetrievalPrecisionMin { get; init; } = 1.0;
    public double RetrievalPrecisionMax { get; init; } = 8.0;
    public double DefaultOperationCost { get; init; } = 0.03;
    public double ModifyGoalCost { get; init; } = 0.03;
    public double RetrieveChunkCost { get; init; } = 0.08;
    public double CreateChunkCost { get; init; } = 0.06;
    public double FlipCardsInitiationCost { get; init; } = 0.05;
    public double FlipCardsPerCardCost { get; init; } = 0.015;
    public double SwitchFocusCost { get; init; } = 0.12;
    public double SemanticInferenceCost { get; init; } = 0.10;
    public int RandomSeed { get; init; } = 0;
}
