using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Infrastructure;

public sealed class VectorSearchOptions
{
    public const string SectionName = "VectorSearch";
    public int HnswEfSearch { get; set; } = 40;
    public int MaxTopK { get; set; } = 50;
    public string HnswIterativeScan { get; set; } = "strict_order";

    public int GetEffectiveEfSearch(int topK)
    {
        if (topK < 1 || topK > MaxTopK)
            throw new ArgumentOutOfRangeException(nameof(topK), $"TopK must be between 1 and {MaxTopK}.");
        return Math.Max(HnswEfSearch, topK);
    }

    public int GetCandidateEfSearch(int candidateK)
    {
        CandidateRetrievalLimits.Validate(candidateK);
        return Math.Max(HnswEfSearch, candidateK);
    }
}
