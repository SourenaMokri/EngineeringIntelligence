using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

internal static class KeywordSearchTelemetry
{
    internal static readonly Counter<long> Requests = AiTelemetry.Meter.CreateCounter<long>("ai.keyword.search.requests");
    internal static readonly Histogram<double> Duration = AiTelemetry.Meter.CreateHistogram<double>("ai.keyword.search.duration", "s");
    internal static readonly Counter<long> ZeroResults = AiTelemetry.Meter.CreateCounter<long>("ai.keyword.search.zero_results");
    internal static readonly Counter<long> Failures = AiTelemetry.Meter.CreateCounter<long>("ai.keyword.search.failures");
}
