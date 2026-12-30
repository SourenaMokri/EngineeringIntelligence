namespace EngineeringIntelligence.AI.Core;

public sealed record RerankedResult(
    string ChunkId,
    string Content,
    double RetrievalScore,
    double RelevanceScore,
    int OriginalRank,
    int NewRank);
