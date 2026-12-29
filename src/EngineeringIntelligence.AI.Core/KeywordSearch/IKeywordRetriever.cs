namespace EngineeringIntelligence.AI.Core;

public interface IKeywordRetriever
{
    Task<IReadOnlyList<KeywordSearchHit>> SearchAsync(
        KeywordRetrievalRequest request, CancellationToken cancellationToken);
}

public sealed record KeywordRetrievalRequest(string Query, int TopK, MetadataFilter? Filters = null, string? ExactErrorCode = null);

public sealed record KeywordSearchHit(string Id, string Title, string Content, double LexicalScore, DocumentMetadata Metadata);
