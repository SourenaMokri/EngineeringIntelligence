using System.Diagnostics;
using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public static class RetrievalTelemetry
{
    public const string SourceName = "AI.Retrieval";

    public static readonly ActivitySource ActivitySource = new(SourceName);
    public static readonly Meter Meter = new(SourceName);

    public static readonly Histogram<double> RerankDuration =
        Meter.CreateHistogram<double>("ai.rerank.duration", unit: "ms");

    public static readonly Counter<long> RerankRequests =
        Meter.CreateCounter<long>("ai.rerank.requests");

    public static readonly Counter<long> RerankFallbacks =
        Meter.CreateCounter<long>("ai.rerank.fallbacks");

    public static readonly Histogram<double> EvaluationDuration = Meter.CreateHistogram<double>("ai.retrieval.evaluation.duration", "ms");
    public static readonly Histogram<long> EvaluationQueries = Meter.CreateHistogram<long>("ai.retrieval.evaluation.queries");
    public static readonly Histogram<double> EvaluationPrecision = Meter.CreateHistogram<double>("ai.retrieval.evaluation.precision");
    public static readonly Histogram<double> EvaluationRecall = Meter.CreateHistogram<double>("ai.retrieval.evaluation.recall");
    public static readonly Histogram<double> EvaluationHitRate = Meter.CreateHistogram<double>("ai.retrieval.evaluation.hit_rate");
    public static readonly Histogram<double> EvaluationMrr = Meter.CreateHistogram<double>("ai.retrieval.evaluation.mrr");
    public static readonly Histogram<double> EvaluationNdcg = Meter.CreateHistogram<double>("ai.retrieval.evaluation.ndcg");

    public static void RecordQuality(string strategy, EvaluationSummary summary, int queryCount)
    {
        var tag = new KeyValuePair<string, object?>("strategy", strategy);
        EvaluationQueries.Record(queryCount, tag);
        EvaluationPrecision.Record(summary.PrecisionAtK, tag);
        EvaluationRecall.Record(summary.RecallAtK, tag);
        EvaluationHitRate.Record(summary.HitRateAtK, tag);
        EvaluationMrr.Record(summary.MrrAtK, tag);
        EvaluationNdcg.Record(summary.NdcgAtK, tag);
    }
}
