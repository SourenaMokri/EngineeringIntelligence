using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

internal static class HybridSearchTelemetry
{
    internal static readonly Histogram<double> Duration = AiTelemetry.Meter.CreateHistogram<double>("ai.hybrid.search.duration", "s");
    internal static readonly Counter<long> RetrievalFailures = AiTelemetry.Meter.CreateCounter<long>("ai.hybrid.search.retrieval.failures");
    internal static readonly Counter<long> PartialResponses = AiTelemetry.Meter.CreateCounter<long>("ai.hybrid.search.partial.responses");
    internal static readonly Histogram<long> Candidates = AiTelemetry.Meter.CreateHistogram<long>("ai.hybrid.search.candidates");
    internal static readonly Histogram<long> Overlap = AiTelemetry.Meter.CreateHistogram<long>("ai.hybrid.search.overlapping.candidates");
}
