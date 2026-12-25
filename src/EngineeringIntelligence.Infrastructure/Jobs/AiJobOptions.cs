namespace EngineeringIntelligence.Infrastructure;

public sealed class AiJobOptions
{
    public int QueueCapacity { get; set; } = 100;
    public int WorkerCount { get; set; } = 2;
    public int TimeoutSeconds { get; set; } = 120;
    public int RetentionMinutes { get; set; } = 30;
    public int SimulatedDelaySeconds { get; set; }
    public int CapacityRetryAttempts { get; set; } = 3;
    public int CapacityRetryDelaySeconds { get; set; } = 2;
}
