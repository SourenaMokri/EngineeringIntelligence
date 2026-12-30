namespace EngineeringIntelligence.Application;

public sealed class HybridSearchOptions
{
    public const string SectionName = "HybridSearch";
    public int RrfK { get; init; } = 60;
    public int CandidateMultiplier { get; init; } = 4;
    public int MaxCandidates { get; init; } = 100;
    public double SemanticWeight { get; init; } = 1.0;
    public double KeywordWeight { get; init; } = 1.0;
    public bool EnablePartialResults { get; init; } = true;
    public int BranchTimeoutSeconds { get; init; } = 10;
}

public sealed class HybridSearchValidationException(string message) : Exception(message);
