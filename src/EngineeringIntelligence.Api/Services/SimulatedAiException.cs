using System.Net;

namespace EngineeringIntelligence.Api.Services;

public sealed class SimulatedAiException : Exception
{
    public HttpStatusCode StatusCode { get; }

    public SimulatedAiException(
        HttpStatusCode statusCode,
        string message) : base(message)
    {
        StatusCode = statusCode;
    }
}
