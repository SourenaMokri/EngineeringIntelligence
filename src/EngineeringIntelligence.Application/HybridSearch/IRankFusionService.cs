using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public interface IRankFusionService
{
    IReadOnlyList<HybridSearchResult> Fuse(IReadOnlyList<SearchCandidate> semanticResults,
        IReadOnlyList<SearchCandidate> keywordResults, int topK, bool includeDiagnostics);
}

public interface IHybridSearchService
{
    Task<HybridSearchResponse> SearchAsync(HybridSearchRequest request, CancellationToken cancellationToken);
}
