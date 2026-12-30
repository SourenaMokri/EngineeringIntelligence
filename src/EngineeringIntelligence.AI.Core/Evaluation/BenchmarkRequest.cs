namespace EngineeringIntelligence.AI.Core;

public sealed record BenchmarkRequest(
    IReadOnlyList<string> Strategies,
    int TopK,
    IReadOnlyList<EvaluationQuery> Queries,
    MetadataFilter? Filters = null,
    IReadOnlyList<EvaluationReport>? Baselines = null);
