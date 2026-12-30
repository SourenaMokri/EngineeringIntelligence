using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record RagEvidence(
    string DocumentId,
    string ChunkId,
    string Title,
    string Content,
    double RetrievalScore,
    double? RerankScore = null,
    DocumentMetadata? Metadata = null);
