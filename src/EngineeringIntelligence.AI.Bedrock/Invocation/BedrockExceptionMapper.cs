using System.Net;
using Amazon.Runtime;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.AI.Bedrock;

public static class BedrockExceptionMapper
{
    public static AiProviderException Map(AmazonServiceException exception) => new(
        exception.ErrorCode switch
        {
            "ThrottlingException" => AiProviderFailure.Throttled,
            "ValidationException" => AiProviderFailure.Validation,
            _ when exception.StatusCode == HttpStatusCode.Forbidden => AiProviderFailure.AccessDenied,
            _ when exception.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
                || (int)exception.StatusCode >= 500 => AiProviderFailure.Unavailable,
            _ => AiProviderFailure.Rejected
        }, exception);
}
