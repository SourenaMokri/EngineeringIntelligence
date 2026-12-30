namespace EngineeringIntelligence.AI.Core;

public sealed record QueryEvaluationResult(
    string QueryId,
    string Query,
    IReadOnlyList<string> RetrievedDocumentIds,
    IReadOnlyList<string> ExpectedDocumentIds,
    IReadOnlyList<string> MissingDocumentIds,
    RetrievalMetrics Metrics,
    double LatencyMs)
{
    public IReadOnlyList<string> MatchedDocumentIds { get; init; } = [];
    public IReadOnlyList<RelevantDocument> RelevanceJudgments { get; init; } = [];
    public IReadOnlyList<RelevantDocument> RetrievedRelevanceGrades { get; init; } = [];
    public int RelevantResultCount => MatchedDocumentIds.Count;
}
