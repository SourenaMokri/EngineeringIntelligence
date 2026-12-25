namespace EngineeringIntelligence.Api.Contracts;

public sealed record AiUsageReport(
    DateTimeOffset GeneratedAt,
    bool Simulated,
    AiUsageSummary Daily,
    AiUsageSummary Monthly);
