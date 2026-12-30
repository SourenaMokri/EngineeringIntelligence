using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record RerankingResponse(
    string RequestedReranker,
    string AppliedReranker,
    bool FallbackUsed,
    int CandidateCount,
    long DurationMs,
    IReadOnlyList<RerankedResult> Results);
