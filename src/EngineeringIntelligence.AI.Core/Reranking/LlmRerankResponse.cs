namespace EngineeringIntelligence.AI.Core;

public sealed record LlmRerankResponse(
    List<LlmRelevanceScore> Results);

public sealed record LlmRelevanceScore(
    int Id,
    double Score);
