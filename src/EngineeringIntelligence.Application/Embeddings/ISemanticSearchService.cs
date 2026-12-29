using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public interface ISemanticSearchService
{
    Task IndexAsync(
        IndexDocumentRequest request,
        CancellationToken cancellationToken);

    Task<SemanticSearchResponse> SearchAsync(
        SemanticSearchRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SearchCandidate>> RetrieveCandidatesAsync(string query, int candidateK, MetadataFilter? filters, CancellationToken cancellationToken);
}
