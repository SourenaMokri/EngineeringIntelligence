using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record HybridSearchResult(string ChunkId, string DocumentId, string Content,
    double FusionScore, SearchResultDiagnostics? Diagnostics)
{
    public string Title { get; init; } = "";
    public DocumentMetadata? Metadata { get; init; }
}

public sealed record SearchResultDiagnostics(int? SemanticRank, int? KeywordRank, double? SemanticScore,
    double? KeywordScore, double SemanticContribution, double KeywordContribution);

public sealed record HybridSearchDiagnostics(int CandidateK, int SemanticCandidates, int KeywordCandidates,
    int UniqueCandidates, int OverlappingCandidates, long SemanticDurationMs, long KeywordDurationMs,
    long FusionDurationMs, long TotalDurationMs);

public sealed record HybridSearchResponse(IReadOnlyList<HybridSearchResult> Results, bool IsPartial,
    IReadOnlyList<string> FailedRetrievers, HybridSearchDiagnostics? Diagnostics);
