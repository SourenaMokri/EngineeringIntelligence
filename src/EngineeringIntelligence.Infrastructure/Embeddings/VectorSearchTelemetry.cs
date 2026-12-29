using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Infrastructure;

internal static class VectorSearchTelemetry
{
    internal static readonly Histogram<double> Duration = AiTelemetry.Meter.CreateHistogram<double>("ai.vector.search.duration", "s");
    internal static readonly Counter<long> Requests = AiTelemetry.Meter.CreateCounter<long>("ai.vector.search.requests");
    internal static readonly Histogram<long> Results = AiTelemetry.Meter.CreateHistogram<long>("ai.vector.search.results");
    internal static readonly Counter<long> Errors = AiTelemetry.Meter.CreateCounter<long>("ai.vector.search.errors");
    internal static readonly Histogram<double> TopScore = AiTelemetry.Meter.CreateHistogram<double>("ai.vector.search.top_score");
}
