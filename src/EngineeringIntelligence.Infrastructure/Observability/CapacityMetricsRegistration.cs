using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Hosting;

namespace EngineeringIntelligence.Infrastructure;

internal sealed class CapacityMetricsRegistration(AiConcurrencyLimiter limiter, AiLimitOptions limits) : IHostedService
{
    private readonly Meter _meter = new(AiCapacityMetrics.MeterName);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _meter.CreateObservableGauge("ai.concurrency.active",
            () => limits.MaxConcurrentInvocations -
                (limiter.GetStatistics()?.CurrentAvailablePermits ?? limits.MaxConcurrentInvocations));
        _meter.CreateObservableGauge("ai.concurrency.queued",
            () => limiter.GetStatistics()?.CurrentQueuedCount ?? 0L);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _meter.Dispose();
        return Task.CompletedTask;
    }
}
