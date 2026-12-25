using System.Diagnostics;
using System.Threading.RateLimiting;

namespace EngineeringIntelligence.AI.Core;

public sealed class AiConcurrencyLimiter : IDisposable
{
    private readonly ConcurrencyLimiter _limiter;
    private readonly AiLimitOptions _options;

    public AiConcurrencyLimiter(AiLimitOptions options)
    {
        _options = options;

        _limiter = new ConcurrencyLimiter(
            new ConcurrencyLimiterOptions
            {
                PermitLimit = options.MaxConcurrentInvocations,

                QueueLimit = options.QueueLimit,

                QueueProcessingOrder =
                    QueueProcessingOrder.OldestFirst
            });
    }

    public async Task<RateLimitLease> AcquireAsync(
        CancellationToken cancellationToken)
    {
        using var timeout =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        timeout.CancelAfter(
            TimeSpan.FromSeconds(
                _options.QueueTimeoutSeconds));

        RateLimitLease lease;
        var started = Stopwatch.GetTimestamp();

        try
        {
            lease = await _limiter.AcquireAsync(
                permitCount: 1,
                cancellationToken: timeout.Token);
        }
        catch (OperationCanceledException ex)
            when (!cancellationToken.IsCancellationRequested)
        {
            AiCapacityMetrics.ConcurrencyRejections.Add(1);

            throw new AiCapacityExceededException(
                "Timed out waiting for AI capacity.", ex);
        }

        finally
        {
            AiCapacityMetrics.WaitDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }

        if (!lease.IsAcquired)
        {
            lease.Dispose();

            AiCapacityMetrics.ConcurrencyRejections.Add(1);

            throw new AiCapacityExceededException(
                "The AI invocation queue is full.");
        }

        return lease;
    }

    public RateLimiterStatistics? GetStatistics()
    {
        return _limiter.GetStatistics();
    }

    public void Dispose()
    {
        _limiter.Dispose();
    }
}
