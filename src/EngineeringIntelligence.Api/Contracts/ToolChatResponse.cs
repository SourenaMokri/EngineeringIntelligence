namespace EngineeringIntelligence.Api.Contracts;

public sealed record ToolChatResponse(
    string Answer,
    string ModelId,
    int ModelCalls,
    int InputTokens,
    int OutputTokens,
    long DurationMs,
    IReadOnlyList<ToolExecution> ToolExecutions
);
