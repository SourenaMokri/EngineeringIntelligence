using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public static class CacheMetrics
{
    public static readonly Counter<long> Requests = AiTelemetry.Meter.CreateCounter<long>("ai.cache.requests");
    public static readonly Histogram<double> LookupDuration = AiTelemetry.Meter.CreateHistogram<double>("ai.cache.lookup.duration", "ms");
    public static readonly Histogram<double> Similarity = AiTelemetry.Meter.CreateHistogram<double>("ai.cache.similarity");
    public static readonly Counter<long> Errors = AiTelemetry.Meter.CreateCounter<long>("ai.cache.errors");
    public static readonly Counter<long> Rejected = AiTelemetry.Meter.CreateCounter<long>("ai.cache.rejected");
    public static readonly Counter<double> AvoidedCost = AiTelemetry.Meter.CreateCounter<double>("ai.cache.avoided.cost");
    public static readonly Counter<double> EmbeddingCost = AiTelemetry.Meter.CreateCounter<double>("ai.cache.embedding.cost");
    private static long _entryCount;
    public static readonly ObservableGauge<long> EntryCount = AiTelemetry.Meter.CreateObservableGauge<long>("ai.cache.entries", () => Interlocked.Read(ref _entryCount));
    public static void SetEntryCount(long count) => Interlocked.Exchange(ref _entryCount, count);
    public static readonly Counter<long> Cleanup = AiTelemetry.Meter.CreateCounter<long>("ai.cache.cleanup");
}
