namespace EngineeringIntelligence.Application;

public sealed record AiJobSnapshot(
    Guid JobId,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    double? DurationMs,
    string? Error);
