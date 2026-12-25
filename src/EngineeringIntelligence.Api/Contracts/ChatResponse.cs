namespace EngineeringIntelligence.Api.Contracts;

public sealed record ChatResponse(
    string Response,
    string ModelId,
    int? InputTokens,
    int? OutputTokens,
    int? TotalTokens,
    long LatencyMs,
    string? StopReason
);
