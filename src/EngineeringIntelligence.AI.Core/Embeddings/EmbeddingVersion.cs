namespace EngineeringIntelligence.AI.Core;

public sealed class EmbeddingVersion
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string Version { get; init; }

    public required string ModelId { get; init; }

    public int Dimensions { get; init; }

    public bool Normalize { get; init; }

    public int ChunkSize { get; init; }

    public int ChunkOverlap { get; init; }

    public required string ChunkingStrategy { get; init; }

    public required string PreprocessingVersion { get; init; }

    public string DistanceMetric { get; init; } = "Cosine";

    public EmbeddingVersionStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? ActivatedAt { get; set; }

    public DateTimeOffset? IndexingStartedAt { get; init; }

    public long IndexRevision { get; init; }
}
