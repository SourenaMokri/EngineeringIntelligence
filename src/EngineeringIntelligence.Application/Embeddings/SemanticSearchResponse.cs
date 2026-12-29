using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record SemanticSearchResponse(
    string Query,
    int TotalDocuments,
    int ResultCount,
    IReadOnlyList<SemanticSearchResult> Results);
