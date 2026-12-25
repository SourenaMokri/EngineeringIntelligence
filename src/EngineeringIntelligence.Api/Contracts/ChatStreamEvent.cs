namespace EngineeringIntelligence.Api.Contracts;

public sealed record ChatStreamEvent(
    string EventType,
    string? Text = null,
    int? InputTokens = null,
    int? OutputTokens = null,
    string? StopReason = null
);
