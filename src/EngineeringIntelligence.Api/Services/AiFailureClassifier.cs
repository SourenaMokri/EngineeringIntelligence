using System.Net;
using Amazon.Runtime;
using Polly.Timeout;

namespace EngineeringIntelligence.Api.Services;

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
            AmazonServiceException service =>
                IsTransientStatusCode(service.StatusCode),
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
