namespace EngineeringIntelligence.AI.Core;

public sealed record EvaluationDataset(
    string Id, string Version, IReadOnlyList<EvaluationQuery> Queries, MetadataFilter? Filters = null);

public sealed record DatasetBenchmarkRequest(
    string DatasetId, IReadOnlyList<string> Strategies, int TopK, string? BaselineId = null);

public sealed record EvaluationBaseline(int SchemaVersion, IReadOnlyList<EvaluationReport> Reports);
