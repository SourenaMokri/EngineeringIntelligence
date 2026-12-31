namespace EngineeringIntelligence.AI.Core;

public interface IKeywordSearchStore
{
    Task<IReadOnlyList<KeywordSearchHit>> SearchAsync(
        KeywordRetrievalRequest request, CancellationToken cancellationToken);

}

public interface IKeywordRetriever
{
    Task<IReadOnlyList<SearchCandidate>> RetrieveAsync(string query, int candidateK, MetadataFilter? filters, CancellationToken cancellationToken);
}

public sealed record KeywordRetrievalRequest(string Query, int TopK, MetadataFilter? Filters = null, string? ExactErrorCode = null, bool IsCandidateRetrieval = false);

public sealed record KeywordSearchHit(string Id, string Title, string Content, double LexicalScore, DocumentMetadata? Metadata)
{
    public string? DocumentId { get; init; }
}
