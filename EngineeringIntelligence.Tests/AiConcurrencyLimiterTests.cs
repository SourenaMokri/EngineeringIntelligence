using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Services;

namespace EngineeringIntelligence.Tests;

public sealed class AiConcurrencyLimiterTests
{
    [Fact]
    public async Task AcquireAsync_ReleasedPermit_AllowsQueuedInvocation()
    {
        using var limiter = CreateLimiter();
        var first = await limiter.AcquireAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var queued = limiter.AcquireAsync(timeout.Token);
            Assert.False(queued.IsCompleted);
            Assert.Equal(1, limiter.GetStatistics()!.CurrentQueuedCount);

            first.Dispose();
            using var next = await queued;
            Assert.True(next.IsAcquired);
            Assert.Equal(0, limiter.GetStatistics()!.CurrentAvailablePermits);
        }
        finally
        {
            first.Dispose();
        }
        Assert.Equal(1, limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    [Fact]
    public async Task AcquireAsync_FullQueue_RejectsAdditionalInvocation()
    {
        using var limiter = CreateLimiter();
        using var first = await limiter.AcquireAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var queued = limiter.AcquireAsync(cancellation.Token);

        var exception = await Assert.ThrowsAsync<AiCapacityExceededException>(() =>
            limiter.AcquireAsync(CancellationToken.None));

        Assert.Equal("The AI invocation queue is full.", exception.Message);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
    }

    [Fact]
    public async Task AcquireAsync_QueueTimeout_ReportsCapacityExceeded()
    {
        using var limiter = CreateLimiter(timeoutSeconds: 1);
        using var first = await limiter.AcquireAsync(CancellationToken.None);

        var exception = await Assert.ThrowsAsync<AiCapacityExceededException>(() =>
            limiter.AcquireAsync(CancellationToken.None));

        Assert.Equal("Timed out waiting for AI capacity.", exception.Message);
        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
        Assert.Equal(0, limiter.GetStatistics()!.CurrentQueuedCount);
    }

    [Fact]
    public async Task AcquireAsync_CallerCancellation_PropagatesCancellation()
    {
        using var limiter = CreateLimiter();
        using var first = await limiter.AcquireAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var queued = limiter.AcquireAsync(cancellation.Token);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        Assert.Equal(0, limiter.GetStatistics()!.CurrentQueuedCount);
    }

    private static AiConcurrencyLimiter CreateLimiter(int timeoutSeconds = 10) => new(
        new AiLimitOptions
        {
            MaxConcurrentInvocations = 1,
            QueueLimit = 1,
            QueueTimeoutSeconds = timeoutSeconds
        });
}
