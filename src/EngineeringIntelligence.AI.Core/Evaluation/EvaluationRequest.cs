namespace EngineeringIntelligence.AI.Core;

public sealed record EvaluationRequest(
    string Strategy,
    int TopK,
    IReadOnlyList<EvaluationQuery> Queries,
    MetadataFilter? Filters = null,
    EvaluationReport? Baseline = null);
