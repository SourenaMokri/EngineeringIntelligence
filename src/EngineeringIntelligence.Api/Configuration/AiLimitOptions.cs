namespace EngineeringIntelligence.Api.Configuration;

public sealed class AiLimitOptions
{
    public int RequestsPerMinute { get; set; } = 10;

    public int MaxConcurrentInvocations { get; set; } = 2;

    public int QueueLimit { get; set; } = 3;

    public int QueueTimeoutSeconds { get; set; } = 10;
}
