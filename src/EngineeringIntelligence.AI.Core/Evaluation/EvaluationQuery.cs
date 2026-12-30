namespace EngineeringIntelligence.AI.Core;

public sealed record EvaluationQuery(
    string QueryId,
    string Query,
    IReadOnlyList<RelevantDocument> RelevantDocuments);
