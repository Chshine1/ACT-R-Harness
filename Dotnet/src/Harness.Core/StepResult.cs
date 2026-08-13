namespace Harness.Core;

public sealed record StepResult(
    bool IsTerminal,
    string StopReason
);