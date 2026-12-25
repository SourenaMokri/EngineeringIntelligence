namespace EngineeringIntelligence.Api.Contracts;

public sealed record AiUsageRecord(
    Guid Id,
    string ModelId,
    DateTimeOffset StartedAt,
    int? InputTokens,
    int? OutputTokens,
    decimal ReservedCostUsd,
    decimal? ActualCostUsd,
    string Status,
    bool Simulated);
