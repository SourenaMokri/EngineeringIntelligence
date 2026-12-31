using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record RagSource(
    string DocumentId,
    string ChunkId,
    string? Title,
    DocumentMetadata? Metadata = null)
{
    public string? SourceUri => Metadata?.Source;
    public string? DocumentVersion => Metadata?.DocumentVersion;
}
