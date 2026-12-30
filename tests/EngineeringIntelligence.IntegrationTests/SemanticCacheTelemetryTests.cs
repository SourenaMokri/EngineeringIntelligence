using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class CacheTelemetryFactAttribute : FactAttribute
{
    public CacheTelemetryFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RUN_CACHE_TELEMETRY_TESTS") != "1")
            Skip = "Set RUN_CACHE_TELEMETRY_TESTS=1 to export synthetic cache metrics to the local collector.";
    }
}
public sealed class SemanticCacheTelemetryTests
{
    [CacheTelemetryFact]
    public void LocalCollector_AcceptsCacheInstrumentsForPrometheusVerification()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddObservability();
        using var host = builder.Build();
        var provider = host.Services.GetRequiredService<MeterProvider>();
        CacheMetrics.Requests.Add(1, new KeyValuePair<string, object?>("status", "Verification"));
        CacheMetrics.LookupDuration.Record(12); CacheMetrics.Similarity.Record(.96);
        CacheMetrics.Errors.Add(0); CacheMetrics.Rejected.Add(0); CacheMetrics.AvoidedCost.Add(.00001);
        CacheMetrics.EmbeddingCost.Add(.000001); CacheMetrics.SetEntryCount(0); CacheMetrics.Cleanup.Add(0);
        Assert.True(provider.ForceFlush(10000));
    }
}
