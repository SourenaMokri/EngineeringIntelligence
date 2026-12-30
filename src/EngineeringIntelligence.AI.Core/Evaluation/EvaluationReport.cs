namespace EngineeringIntelligence.AI.Core;

public sealed record EvaluationReport(
    string Strategy,
    int TopK,
    int TotalQueries,
    EvaluationSummary Summary,
    IReadOnlyList<QueryEvaluationResult> Results)
{
    public int SchemaVersion { get; init; } = 1;
    public string EvaluationUnit { get; init; } = "document";
    public int CandidateCount { get; init; } = 20;
    public string DatasetFingerprint { get; init; } = "";
    public string? DatasetId { get; init; }
    public string? DatasetVersion { get; init; }
    public RetrievalQualityGateResult? QualityGates { get; init; }
}
