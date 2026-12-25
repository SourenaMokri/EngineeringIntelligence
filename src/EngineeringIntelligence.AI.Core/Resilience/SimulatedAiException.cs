using System.Net;

namespace EngineeringIntelligence.AI.Core;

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
