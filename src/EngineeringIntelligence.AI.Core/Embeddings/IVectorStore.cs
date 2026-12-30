namespace EngineeringIntelligence.AI.Core;

public interface IVectorStore
{
    Task UpsertAsync(
        VectorDocument document,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SemanticSearchResult>> SearchAsync(
        float[] queryEmbedding,
        int topK,
        double? minimumScore,
        CancellationToken cancellationToken,
        MetadataFilter? filters = null);

    Task<int> CountAsync(
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SemanticSearchResult>> SearchCandidatesAsync(float[] queryEmbedding, int candidateK,
        CancellationToken cancellationToken, MetadataFilter? filters = null);
}
