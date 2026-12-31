using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class RagOptions
{
    public const string SectionName = "Rag";
    public int MaxQuestionLength { get; set; } = 2000;
    public int MaxTopK { get; set; } = 20;
    public int CandidateCount { get; set; } = 20;
    public RerankerType Reranker { get; set; } = RerankerType.Keyword;
    public int MaxOutputTokens { get; set; } = 1024;
    public int MaxContextTokens { get; set; } = 4000;
    public int ModelContextWindowTokens { get; set; } = 8192;
    public int PromptReserveTokens { get; set; } = 1024;
    public float Temperature { get; set; } = 0.1f;

    public bool IsValid() => MaxQuestionLength is >= 1 and <= 2000 && MaxTopK is >= 1 and <= 20
        && CandidateCount >= MaxTopK && CandidateCount <= 20 && Enum.IsDefined(Reranker)
        && MaxOutputTokens > 0 && MaxContextTokens > 0 && PromptReserveTokens >= 1024
        && ModelContextWindowTokens > (long)MaxOutputTokens + PromptReserveTokens + (MaxQuestionLength * 6L + 5) / 4
        && float.IsFinite(Temperature) && Temperature is >= 0 and <= 1;
}
