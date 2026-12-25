namespace EngineeringIntelligence.Api.Contracts;

public sealed record ToolExecution(
    string ToolName,
    string Argument,
    bool Success,
    long DurationMs
);
