using EngineeringIntelligence.Api.Configuration;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace EngineeringIntelligence.Api.Services;

public sealed class AiResiliencePipeline
{
    private static readonly ResiliencePropertyKey<string> ModelIdKey = new("ai.model_id");
    private static readonly ResiliencePropertyKey<bool> SimulatedKey = new("ai.simulated");
    private readonly ResiliencePipeline _primary;
    private readonly ResiliencePipeline _fallback;
    private readonly ResiliencePipeline _totalTimeout;
    private readonly ResiliencePipeline _attemptTimeout;

    private readonly ILogger<AiResiliencePipeline> _logger;

    public AiResiliencePipeline(
        IOptions<AiResilienceOptions> options,
        ILogger<AiResiliencePipeline> logger)
    {
        _logger = logger;

        var settings = options.Value;

        _attemptTimeout = new ResiliencePipelineBuilder()
            .AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = TimeSpan.FromSeconds(settings.AttemptTimeoutSeconds),
                OnTimeout = args =>
                {
                    _logger.LogWarning(
                        "AI provider attempt timed out after {Timeout}",
                        args.Timeout);
                    return default;
                }
            })
            .Build();

        _totalTimeout = new ResiliencePipelineBuilder()
            .AddTimeout(TimeSpan.FromSeconds(
                settings.TotalTimeoutSeconds))
            .Build();

        _primary = BuildPipeline(
            settings,
            "Primary",
            enableRetries: true);

        _fallback = BuildPipeline(
            settings,
            "Fallback",
            enableRetries: false);
    }

    private ResiliencePipeline BuildPipeline(
        AiResilienceOptions settings,
        string name,
        bool enableRetries)
    {
        var builder = new ResiliencePipelineBuilder();

        builder.AddCircuitBreaker(
            new CircuitBreakerStrategyOptions
            {
                FailureRatio = settings.FailureRatio,

                MinimumThroughput =
                    settings.MinimumThroughput,

                SamplingDuration = TimeSpan.FromSeconds(
                    settings.SamplingDurationSeconds),

                BreakDuration = TimeSpan.FromSeconds(
                    settings.BreakDurationSeconds),

                ShouldHandle = new PredicateBuilder()
                    .Handle<Exception>(
                        ex => ex is not (AiBudgetExceededException or AiCapacityExceededException) &&
                              AiFailureClassifier.IsTransient(ex)),

                OnOpened = args =>
                {
                    _logger.LogWarning(
                        "{Pipeline} circuit opened for {Duration}",
                        name,
                        args.BreakDuration);

                    return default;
                },

                OnClosed = args =>
                {
                    _logger.LogInformation(
                        "{Pipeline} circuit closed",
                        name);

                    return default;
                },

                OnHalfOpened = args =>
                {
                    _logger.LogInformation(
                        "{Pipeline} circuit half-open",
                        name);

                    return default;
                }
            });

        if (enableRetries)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts =
                    settings.MaxRetryAttempts,

                Delay = TimeSpan.FromMilliseconds(
                    settings.BaseDelayMilliseconds),

                BackoffType = DelayBackoffType.Exponential,

                UseJitter = true,

                ShouldHandle = new PredicateBuilder()
                    .Handle<Exception>(
                        ex => ex is not (AiBudgetExceededException or AiCapacityExceededException) &&
                              AiFailureClassifier.IsTransient(ex)),

                OnRetry = args =>
                {
                    AiTelemetry.RecordRetry(
                        args.Context.Properties.GetValue(ModelIdKey, "unknown"),
                        args.Context.Properties.GetValue(SimulatedKey, false),
                        args.AttemptNumber + 1);

                    _logger.LogWarning(
                        "AI retry {Attempt} after {Delay} ms. " +
                        "Failure type: {ExceptionType}",
                        args.AttemptNumber + 1,
                        args.RetryDelay.TotalMilliseconds,
                        args.Outcome.Exception?.GetType().Name);

                    return default;
                }
            });
        }

        return builder.Build();
    }

    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> primary,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<T>>? fallback = null,
        string modelId = "unknown",
        bool simulated = false,
        Func<CancellationToken, Task<IDisposable>>? acquireAttemptLease = null)
    {
        return await _totalTimeout.ExecuteAsync(
            async totalToken =>
            {
                try
                {
                    return await ExecutePrimaryAsync(
                        primary, totalToken, modelId, simulated, acquireAttemptLease);
                }
                catch (Exception ex) when (
                    ex is not (AiBudgetExceededException or AiCapacityExceededException) &&
                    fallback is not null &&
                    !totalToken.IsCancellationRequested &&
                    (AiFailureClassifier.IsTransient(ex) ||
                     ex is BrokenCircuitException))
                {
                    _logger.LogWarning(
                        "Primary AI model unavailable. " +
                        "Executing fallback model.");

                    return await _fallback.ExecuteAsync(
                        ct => ExecuteAttemptAsync(fallback!, ct, acquireAttemptLease),
                        totalToken);
                }
            },
            cancellationToken);
    }

    private async ValueTask<T> ExecutePrimaryAsync<T>(
        Func<CancellationToken, Task<T>> primary,
        CancellationToken cancellationToken,
        string modelId,
        bool simulated,
        Func<CancellationToken, Task<IDisposable>>? acquireAttemptLease)
    {
        var context = ResilienceContextPool.Shared.Get(cancellationToken);
        context.Properties.Set(ModelIdKey, modelId);
        context.Properties.Set(SimulatedKey, simulated);

        try
        {
            return await _primary.ExecuteAsync(
                ctx => ExecuteAttemptAsync(primary, ctx.CancellationToken, acquireAttemptLease),
                context);
        }
        finally
        {
            ResilienceContextPool.Shared.Return(context);
        }
    }

    private async ValueTask<T> ExecuteAttemptAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<IDisposable>>? acquireAttemptLease)
    {
        using var lease = acquireAttemptLease is null
            ? null
            : await acquireAttemptLease(cancellationToken);

        return await _attemptTimeout.ExecuteAsync(
            ct => new ValueTask<T>(operation(ct)),
            cancellationToken);
    }
}
