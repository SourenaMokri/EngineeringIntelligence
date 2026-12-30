namespace EngineeringIntelligence.AI.Core;

public sealed record RerankCandidate(
    string ChunkId,
    string Content,
    double RetrievalScore,
    int OriginalRank);
