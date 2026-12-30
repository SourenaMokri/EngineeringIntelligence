namespace EngineeringIntelligence.AI.Core;

public sealed record VersionedEmbedding(
    Guid Id,
    Guid EmbeddingVersionId,
    string DocumentId,
    string ChunkId,
    string ContentHash,
    float[] Embedding,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
