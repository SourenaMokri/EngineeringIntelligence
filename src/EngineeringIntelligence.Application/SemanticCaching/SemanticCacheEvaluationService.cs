using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed record SemanticCacheEvaluationPair(string Id, string Question, string Candidate, bool ExpectedMatch, string Category);
public interface ISemanticCacheEvaluationDataset { Task<IReadOnlyList<SemanticCacheEvaluationPair>> LoadAsync(CancellationToken token); }
public sealed record CacheConfusionMatrix(int TruePositives, int TrueNegatives, int FalsePositives, int FalseNegatives,
    double Precision, double Recall, double F1);
public sealed record CacheThresholdEvaluation(double Threshold, CacheConfusionMatrix SimilarityOnly, CacheConfusionMatrix Validated);
public sealed record SemanticCacheEvaluationReport(string EmbeddingVersion, int Pairs, int EmbeddingCalls,
    int EmbeddingInputTokens, decimal EstimatedInferenceCost, IReadOnlyList<CacheThresholdEvaluation> Thresholds);

public sealed class SemanticCacheEvaluationService(ICacheContextResolver contexts, ISemanticCacheEvaluationDataset dataset,
    IEmbeddingService embeddings, ISemanticMatchValidator validator, AiCostCalculator costs, IOptions<SemanticCacheOptions> options)
{
    public async Task<SemanticCacheEvaluationReport> EvaluateAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(options.Value.EvaluationTimeoutSeconds));
        token = deadline.Token;
        var context = await contexts.ResolveAsync(token);
        if (context.Embedding.VersionId == Guid.Empty) throw new InvalidOperationException("Enable caching and register an active embedding version before evaluation.");
        var pairs = await dataset.LoadAsync(token);
        var vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);
        int inputTokens = 0;
        foreach (var question in pairs.SelectMany(p => new[] { p.Question, p.Candidate }).Distinct(StringComparer.Ordinal))
        {
            var result = await embeddings.EmbedAsync(question, context.Embedding, token);
            vectors.Add(question, result.Embedding);
            inputTokens += result.InputTokens;
        }
        var scored = pairs.Select(p => (Pair: p, Similarity: Cosine(vectors[p.Question], vectors[p.Candidate]))).ToArray();
        var reports = new[] { .80, .85, .90, .92, .95, .97, .99 }.Select(threshold => new CacheThresholdEvaluation(threshold,
            Calculate(scored.Select(p => (p.Pair.ExpectedMatch, p.Similarity >= threshold))),
            Calculate(scored.Select(p => (p.Pair.ExpectedMatch, validator.IsMatch(p.Pair.Question, p.Pair.Candidate, p.Similarity, threshold)))))).ToArray();
        var cost = costs.Calculate(context.Embedding.ModelId, inputTokens, 0);
        CacheMetrics.EmbeddingCost.Add((double)cost);
        return new(context.Embedding.Version, pairs.Count, vectors.Count, inputTokens, cost, reports);
    }
    public static double Cosine(float[] a, float[] b)
        => VectorSimilarity.CosineSimilarity(a, b);
    public static CacheConfusionMatrix Calculate(IEnumerable<(bool Expected, bool Actual)> predictions)
    {
        int tp = 0, tn = 0, fp = 0, fn = 0;
        foreach (var (expected, actual) in predictions)
            if (expected) { if (actual) tp++; else fn++; } else { if (actual) fp++; else tn++; }
        var precision = tp + fp == 0 ? 0 : (double)tp / (tp + fp);
        var recall = tp + fn == 0 ? 0 : (double)tp / (tp + fn);
        return new(tp, tn, fp, fn, precision, recall, precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall));
    }
}
