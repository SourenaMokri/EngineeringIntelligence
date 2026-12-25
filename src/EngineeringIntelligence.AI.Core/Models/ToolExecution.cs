namespace EngineeringIntelligence.AI.Core;

public sealed record ToolExecution(
    string ToolName,
    string Argument,
    bool Success,
    long DurationMs
);
