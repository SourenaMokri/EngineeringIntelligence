namespace EngineeringIntelligence.AI.Core;

public sealed record AiUsageReport(
    DateTimeOffset GeneratedAt,
    bool Simulated,
    AiUsageSummary Daily,
    AiUsageSummary Monthly);
