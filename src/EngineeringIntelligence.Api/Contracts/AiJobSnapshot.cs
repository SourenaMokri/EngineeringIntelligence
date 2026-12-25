namespace EngineeringIntelligence.Api.Contracts;

public sealed record AiJobSnapshot(
    Guid JobId,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    double? DurationMs,
    string? Error);
