namespace EngineeringIntelligence.Application;

public sealed record MeetingSummaryResponse(
    string Summary,
    string PromptVersion,
    string ModelId,
    int? InputTokens,
    int? OutputTokens,
    int? TotalTokens,
    long LatencyMs,
    string? StopReason);
