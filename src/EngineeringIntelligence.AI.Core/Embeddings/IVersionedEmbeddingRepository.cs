namespace EngineeringIntelligence.AI.Core;

public interface IVersionedEmbeddingRepository
{
    Task<VersionedEmbedding?> GetAsync(Guid versionId, string chunkId, CancellationToken cancellationToken = default);

    Task UpsertAsync(VersionedEmbedding embedding, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SearchCandidate>> SearchAsync(Guid versionId, float[] queryEmbedding, int topK,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SearchCandidate>> SearchAsync(EmbeddingProfile profile, float[] queryEmbedding, int topK,
        MetadataFilter? filters, double? minimumScore, CancellationToken token)
        => SearchAsync(profile.VersionId, queryEmbedding, topK, token);

    Task<IReadOnlyList<KeywordSearchHit>> KeywordAsync(EmbeddingProfile profile, KeywordRetrievalRequest request, CancellationToken token)
        => throw new NotSupportedException();
}
