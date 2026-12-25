using Amazon.BedrockRuntime.Model;

namespace EngineeringIntelligence.AI.Bedrock;

public interface IResilientBedrockInvoker
{
    Task<ConverseResponse> ConverseAsync(
        ConverseRequest request,
        CancellationToken cancellationToken = default,
        bool allowFallback = false);
}
