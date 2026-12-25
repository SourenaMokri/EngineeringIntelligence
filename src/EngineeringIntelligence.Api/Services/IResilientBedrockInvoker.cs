using Amazon.BedrockRuntime.Model;

namespace EngineeringIntelligence.Api.Services;

public interface IResilientBedrockInvoker
{
    Task<ConverseResponse> ConverseAsync(
        ConverseRequest request,
        CancellationToken cancellationToken = default,
        bool allowFallback = false);
}
