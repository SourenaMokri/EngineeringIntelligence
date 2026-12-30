namespace EngineeringIntelligence.AI.Core;

public sealed record EmbeddingProfile(
    Guid VersionId,
    string Version,
    string ModelId,
    int Dimensions,
    bool Normalize)
{
    public int ChunkSize { get; init; } = 50000;
    public int ChunkOverlap { get; init; }
    public string ChunkingStrategy { get; init; } = "WholeDocument";
    public string PreprocessingVersion { get; init; } = "TitleContentV1";
    public string DistanceMetric { get; init; } = "Cosine";
}
