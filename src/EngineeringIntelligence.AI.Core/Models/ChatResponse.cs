namespace EngineeringIntelligence.AI.Core;

public sealed record ChatResponse(
    string Response,
    string ModelId,
    int? InputTokens,
    int? OutputTokens,
    int? TotalTokens,
    long LatencyMs,
    string? StopReason
);
