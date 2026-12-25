using Amazon.BedrockRuntime.Model;
using EngineeringIntelligence.Api.Configuration;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Services;

public sealed class MeteredBedrockExecutor(
    AiUsageLedger usageLedger,
    IOptions<AiCostOptions> options,
    AiOperationObserver observer,
    ILogger<MeteredBedrockExecutor> logger)
{
    public async Task<ConverseResponse> ExecuteAsync(
        ConverseRequest request,
        Func<CancellationToken, Task<ConverseResponse>> operation,
        bool simulated,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        request.InferenceConfig ??= new InferenceConfiguration();

        request.InferenceConfig.MaxTokens ??=
            options.Value.DefaultMaxOutputTokens;

        var maxOutputTokens =
            request.InferenceConfig.MaxTokens.Value;

        if (maxOutputTokens <= 0)
        {
            throw new ArgumentException(
                "MaxTokens must be greater than zero.");
        }

        var reservationId = usageLedger.Reserve(
            request.ModelId,
            maxOutputTokens,
            simulated);

        try
        {
            var response = await observer.ObserveAsync(
                operationType: "model",
                operationName: request.ModelId,
                simulated: simulated,
                operation: operation,
                cancellationToken: cancellationToken);

            if (response.Usage?.InputTokens is int inputTokens &&
                response.Usage?.OutputTokens is int outputTokens)
            {
                usageLedger.Complete(
                    reservationId,
                    inputTokens,
                    outputTokens);

                logger.LogInformation(
                    "Inference completed. Model: {ModelId}, " +
                    "Input: {InputTokens}, Output: {OutputTokens}, " +
                    "Simulated: {Simulated}",
                    request.ModelId,
                    inputTokens,
                    outputTokens,
                    simulated);
            }
            else
            {
                usageLedger.MarkUnknown(reservationId);
            }

            return response;
        }
        catch
        {
            usageLedger.MarkUnknown(reservationId);

            throw;
        }
    }
}
