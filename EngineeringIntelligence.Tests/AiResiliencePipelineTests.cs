using System.Net;
using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class AiResiliencePipelineTests
{
    [Fact]
    public async Task ExecuteAsync_TransientFailure_RetriesPrimary()
    {
        var calls = 0;
        var pipeline = CreatePipeline();

        var result = await pipeline.ExecuteAsync(
            _ => ++calls < 3
                ? Task.FromException<string>(new SimulatedAiException(
                    HttpStatusCode.ServiceUnavailable, "Unavailable"))
                : Task.FromResult("success"),
            CancellationToken.None);

        Assert.Equal("success", result);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task ExecuteAsync_RetriesExhausted_InvokesFallbackOnce()
    {
        var primaryCalls = 0;
        var fallbackCalls = 0;
        var pipeline = CreatePipeline();

        var result = await pipeline.ExecuteAsync<string>(
            _ =>
            {
                primaryCalls++;
                throw new SimulatedAiException(
                    HttpStatusCode.TooManyRequests, "Throttled");
            },
            CancellationToken.None,
            _ =>
            {
                fallbackCalls++;
                return Task.FromResult("fallback");
            });

        Assert.Equal("fallback", result);
        Assert.Equal(3, primaryCalls);
        Assert.Equal(1, fallbackCalls);
    }

    [Fact]
    public async Task ExecuteAsync_PermanentFailure_DoesNotRetryOrFallback()
    {
        var calls = 0;
        var fallbackCalled = false;
        var pipeline = CreatePipeline();

        await Assert.ThrowsAsync<SimulatedAiException>(() =>
            pipeline.ExecuteAsync<string>(
                _ =>
                {
                    calls++;
                    throw new SimulatedAiException(
                        HttpStatusCode.BadRequest, "Invalid request");
                },
                CancellationToken.None,
                _ =>
                {
                    fallbackCalled = true;
                    return Task.FromResult("fallback");
                }));

        Assert.Equal(1, calls);
        Assert.False(fallbackCalled);
    }

    [Fact]
    public async Task ExecuteAsync_CallerCancellation_DoesNotInvokeFallback()
    {
        using var cancellation = new CancellationTokenSource();
        var fallbackCalled = false;
        var pipeline = CreatePipeline();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pipeline.ExecuteAsync<string>(
                ct =>
                {
                    cancellation.Cancel();
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult("unreachable");
                },
                cancellation.Token,
                _ =>
                {
                    fallbackCalled = true;
                    return Task.FromResult("fallback");
                }));

        Assert.False(fallbackCalled);
    }

    [Fact]
    public async Task ExecuteAsync_BudgetExceeded_DoesNotRetryFallbackOrOpenCircuit()
    {
        var pipeline = CreatePipeline();
        var primaryCalls = 0;
        var fallbackCalls = 0;
        var budgetException = new AiBudgetExceededException("daily", 1m, 0m, 0.1m);

        for (var i = 0; i < 6; i++)
        {
            var thrown = await Assert.ThrowsAsync<AiBudgetExceededException>(() =>
                pipeline.ExecuteAsync<string>(
                    _ =>
                    {
                        primaryCalls++;
                        throw budgetException;
                    },
                    CancellationToken.None,
                    _ =>
                    {
                        fallbackCalls++;
                        return Task.FromResult("fallback");
                    }));

            Assert.Same(budgetException, thrown);
        }

        Assert.Equal(6, primaryCalls);
        Assert.Equal(0, fallbackCalls);
        Assert.Equal("success", await pipeline.ExecuteAsync(
            _ => Task.FromResult("success"), CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteAsync_CapacityExceeded_DoesNotRetryFallbackOrOpenCircuit()
    {
        var pipeline = CreatePipeline();
        var calls = 0;
        var fallbackCalls = 0;
        var capacityException = new AiCapacityExceededException("Queue full");

        for (var i = 0; i < 6; i++)
        {
            var thrown = await Assert.ThrowsAsync<AiCapacityExceededException>(() =>
                pipeline.ExecuteAsync<string>(
                    _ =>
                    {
                        calls++;
                        throw capacityException;
                    },
                    CancellationToken.None,
                    _ =>
                    {
                        fallbackCalls++;
                        return Task.FromResult("fallback");
                    }));

            Assert.Same(capacityException, thrown);
        }

        Assert.Equal(6, calls);
        Assert.Equal(0, fallbackCalls);
        Assert.Equal("success", await pipeline.ExecuteAsync(
            _ => Task.FromResult("success"), CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteAsync_QueueWait_DoesNotConsumeProviderTimeout()
    {
        using var limiter = new AiConcurrencyLimiter(new AiLimitOptions
        {
            MaxConcurrentInvocations = 1,
            QueueLimit = 1,
            QueueTimeoutSeconds = 4
        });
        using var occupied = await limiter.AcquireAsync(CancellationToken.None);
        var pipeline = new AiResiliencePipeline(
            Options.Create(new AiResilienceOptions
            {
                AttemptTimeoutSeconds = 1,
                TotalTimeoutSeconds = 5,
                BaseDelayMilliseconds = 1
            }),
            NullLogger<AiResiliencePipeline>.Instance);
        var calls = 0;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var operation = pipeline.ExecuteAsync(
            _ =>
            {
                calls++;
                return Task.FromResult("success");
            },
            cancellation.Token,
            acquireAttemptLease: async ct => await limiter.AcquireAsync(ct));

        await Task.Delay(TimeSpan.FromMilliseconds(1100), cancellation.Token);
        occupied.Dispose();

        Assert.Equal("success", await operation);
        Assert.Equal(1, calls);
        Assert.Equal(1, limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    private static AiResiliencePipeline CreatePipeline()
    {
        return new AiResiliencePipeline(
            Options.Create(new AiResilienceOptions
            {
                BaseDelayMilliseconds = 1
            }),
            NullLogger<AiResiliencePipeline>.Instance);
    }
}
