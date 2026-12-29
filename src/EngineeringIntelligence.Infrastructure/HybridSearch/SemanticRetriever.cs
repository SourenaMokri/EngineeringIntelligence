using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Infrastructure;

public sealed class SemanticRetriever(ISemanticSearchService service) : ISemanticRetriever
{
    public async Task<IReadOnlyList<SearchCandidate>> RetrieveAsync(string query, int candidateK, MetadataFilter? filters, CancellationToken cancellationToken)
    {
        CandidateRetrievalLimits.Validate(candidateK);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await service.RetrieveCandidatesAsync(query, candidateK, filters, cancellationToken);
        }
        catch (Exception exception) when (RetrievalFailureClassifier.IsExpected(exception))
        {
            throw new RetrievalUnavailableException("Semantic retrieval is unavailable.", exception);
        }
    }
}
