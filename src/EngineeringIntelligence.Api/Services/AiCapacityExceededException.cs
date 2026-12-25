namespace EngineeringIntelligence.Api.Services;

public sealed class AiCapacityExceededException
    : Exception
{
    public AiCapacityExceededException(string message)
        : base(message)
    {
    }

    public AiCapacityExceededException(
        string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
