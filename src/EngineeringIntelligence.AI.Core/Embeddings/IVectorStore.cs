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
        CancellationToken cancellationToken);

    Task<int> CountAsync(
        CancellationToken cancellationToken);
}
