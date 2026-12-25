using Amazon.BedrockRuntime.Model;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Bedrock;

public sealed class MeteredBedrockExecutor(
    AiInvocationAccounting accounting,
    IOptions<AiCostOptions> options)
{
    public async Task<ConverseResponse> ExecuteAsync(
        ConverseRequest request,
        Func<CancellationToken, Task<ConverseResponse>> operation,
        bool simulated,
        CancellationToken cancellationToken,
        CancellationToken callerCancellationToken = default)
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

        using var attempt = accounting.Begin(request.ModelId, maxOutputTokens, simulated);
        try
        {
            var response = await operation(cancellationToken);
            attempt.Complete(response.Usage?.InputTokens, response.Usage?.OutputTokens);
            return response;
        }
        catch (Exception exception)
        {
            attempt.Fail(exception, callerCancellationToken);
            throw;
        }
    }
}
