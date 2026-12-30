using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public static class EmbeddingVersionTelemetry
{
    private static readonly Meter Meter = AiTelemetry.Meter;
    public static readonly Counter<long> Chunks = Meter.CreateCounter<long>("ai.embedding.reindex.chunks");
    public static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>("ai.embedding.reindex.duration", "s");
    public static readonly Counter<long> Switches = Meter.CreateCounter<long>("ai.embedding.version.switches");
    public static readonly Counter<long> Recoveries = Meter.CreateCounter<long>("ai.embedding.reindex.claims");
}
