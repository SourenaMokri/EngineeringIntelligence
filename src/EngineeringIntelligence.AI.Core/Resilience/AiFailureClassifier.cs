using System.Net;
using Polly.Timeout;

namespace EngineeringIntelligence.AI.Core;

public static class AiFailureClassifier
{
    public static bool IsTransient(Exception exception)
    {
        return exception switch
        {
            AiBudgetExceededException or AiCapacityExceededException => false,
            OperationCanceledException => false,
            TimeoutRejectedException => true,
            TimeoutException => true,
            SimulatedAiException simulated =>
                IsTransientStatusCode(simulated.StatusCode),
            AiProviderException provider =>
                provider.Failure is AiProviderFailure.Throttled or AiProviderFailure.Unavailable,
            HttpRequestException request =>
                request.StatusCode is null ||
                IsTransientStatusCode(request.StatusCode.Value),
            _ => false
        };
    }

    private static bool IsTransientStatusCode(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            || (int)statusCode is >= 500 and <= 599;
    }
}
