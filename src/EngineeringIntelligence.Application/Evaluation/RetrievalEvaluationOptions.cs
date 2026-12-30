using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class RetrievalEvaluationOptions
{
    public const string SectionName = "RetrievalEvaluation";
    public int MaxTopK { get; set; } = 20;
    public int MaxQueries { get; set; } = 20;
    public int MaxStrategies { get; set; } = 4;
    public int CandidateCount { get; set; } = 20;
    public int MaxRelevantDocuments { get; set; } = 1000;
    public int MaxDatasetBytes { get; set; } = 1_048_576;
    public int TimeoutSeconds { get; set; } = 120;
    public string DataDirectory { get; set; } = "EvaluationData";
    public Dictionary<string, string> Datasets { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Baselines { get; set; } = new(StringComparer.Ordinal);
    public RetrievalQualityGates QualityGates { get; set; } = new()
    {
        MinimumRecall = 0.80, MinimumMrr = 0.75, MinimumNdcg = 0.80,
        MaximumP95LatencyMs = 500, MaximumNdcgRegression = 0.03
    };

    public bool IsValid() => MaxTopK is >= 1 and <= 20 && MaxQueries is >= 1 and <= 100
        && MaxStrategies is >= 1 and <= 4 && CandidateCount >= MaxTopK && CandidateCount <= 20
        && MaxRelevantDocuments is >= 1 and <= 10000 && MaxDatasetBytes is >= 1024 and <= 10_485_760
        && TimeoutSeconds is >= 1 and <= 600 && !string.IsNullOrWhiteSpace(DataDirectory)
        && Datasets is not null && Baselines is not null && QualityGates is not null && QualityGates.IsValid();
}

public interface IEvaluationDatasetStore
{
    Task<EvaluationDataset> LoadDatasetAsync(string id, CancellationToken cancellationToken);
    Task<EvaluationBaseline> LoadBaselineAsync(string id, CancellationToken cancellationToken);
}
