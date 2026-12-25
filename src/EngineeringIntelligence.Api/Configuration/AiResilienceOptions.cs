namespace EngineeringIntelligence.Api.Configuration;

public sealed class AiResilienceOptions
{
    public int MaxRetryAttempts { get; set; } = 2;

    public int BaseDelayMilliseconds { get; set; } = 500;

    public int AttemptTimeoutSeconds { get; set; } = 10;

    public int TotalTimeoutSeconds { get; set; } = 35;

    public double FailureRatio { get; set; } = 0.5;

    public int MinimumThroughput { get; set; } = 4;

    public int SamplingDurationSeconds { get; set; } = 30;

    public int BreakDurationSeconds { get; set; } = 20;

    public string? FallbackModelId { get; set; }
}
