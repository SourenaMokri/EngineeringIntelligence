using System.Diagnostics.Metrics;

namespace EngineeringIntelligence.Api.Services;

public static class AiCapacityMetrics
{
    public const string MeterName =
        "EngineeringIntelligence.Capacity";

    public static readonly Meter Meter =
        new(MeterName);

    public static readonly Counter<long> RateLimitRejections =
        Meter.CreateCounter<long>(
            "ai.rate_limit.rejections");

    public static readonly Counter<long> ConcurrencyRejections =
        Meter.CreateCounter<long>(
            "ai.concurrency.rejections");

    public static readonly Histogram<double> WaitDuration =
        Meter.CreateHistogram<double>(
            "ai.concurrency.wait.duration",
            unit: "ms");
}
