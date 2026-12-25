using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Bedrock;

public sealed class ResilientBedrockInvoker
    : IResilientBedrockInvoker
{
    private readonly IAmazonBedrockRuntime _bedrock;

    private readonly AiResiliencePipeline _pipeline;

    private readonly MeteredBedrockExecutor _meteredExecutor;

    private readonly AiConcurrencyLimiter _concurrencyLimiter;

    private readonly AiResilienceOptions _options;

    private readonly ILogger<ResilientBedrockInvoker> _logger;

    public ResilientBedrockInvoker(
        IAmazonBedrockRuntime bedrock,
        AiResiliencePipeline pipeline,
        MeteredBedrockExecutor meteredExecutor,
        AiConcurrencyLimiter concurrencyLimiter,
        IOptions<AiResilienceOptions> options,
        ILogger<ResilientBedrockInvoker> logger)
    {
        _bedrock = bedrock;
        _pipeline = pipeline;
        _meteredExecutor = meteredExecutor;
        _concurrencyLimiter = concurrencyLimiter;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ConverseResponse> ConverseAsync(
        ConverseRequest request,
        CancellationToken cancellationToken = default,
        bool allowFallback = false)
    {
        var primaryModelId = request.ModelId;
        var fallbackModelId = _options.FallbackModelId;
        AiTelemetry.RecordInvocation(primaryModelId, streaming: false);

        Func<CancellationToken, Task<ConverseResponse>>?
            fallback = null;

        if (allowFallback &&
            !string.IsNullOrWhiteSpace(fallbackModelId) &&
            !string.Equals(
                primaryModelId,
                fallbackModelId,
                StringComparison.Ordinal))
        {
            fallback = async ct =>
            {
                _logger.LogWarning(
                    "Switching from {PrimaryModel} to {FallbackModel}",
                    primaryModelId,
                    fallbackModelId);

                request.ModelId = fallbackModelId;

                try
                {
                    AiTelemetry.RecordFallback(primaryModelId, fallbackModelId, simulated: false);

                    return await ExecuteAttemptAsync(
                        request,
                        ct,
                        cancellationToken);
                }
                finally
                {
                    request.ModelId = primaryModelId;
                }
            };
        }

        return await _pipeline.ExecuteAsync(
            ct => ExecuteAttemptAsync(request, ct, cancellationToken),
            cancellationToken,
            fallback,
            modelId: primaryModelId,
            simulated: false,
            acquireAttemptLease: async ct => await _concurrencyLimiter.AcquireAsync(ct));
    }

    private async Task<ConverseResponse> ExecuteAttemptAsync(
        ConverseRequest request,
        CancellationToken cancellationToken,
        CancellationToken callerCancellationToken)
    {
        return await _meteredExecutor.ExecuteAsync(
            request,
            async ct =>
            {
                try { return await _bedrock.ConverseAsync(request, ct); }
                catch (AmazonServiceException exception) { throw BedrockExceptionMapper.Map(exception); }
            },
            simulated: false,
            cancellationToken: cancellationToken,
            callerCancellationToken: callerCancellationToken);
    }
}
