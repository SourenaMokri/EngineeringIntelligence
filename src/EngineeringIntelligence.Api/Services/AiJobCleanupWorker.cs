namespace EngineeringIntelligence.Api.Services;

public sealed class AiJobCleanupWorker(
    AiJobStore store,
    IConfiguration configuration,
    ILogger<AiJobCleanupWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            TimeSpan.FromMinutes(1));

        while (await timer.WaitForNextTickAsync(
            stoppingToken))
        {
            var retentionMinutes = Math.Max(
                1,
                configuration.GetValue<int>(
                    "AiJobs:RetentionMinutes", 30));

            var removed = store.RemoveExpired(
                TimeSpan.FromMinutes(retentionMinutes));

            if (removed > 0)
            {
                logger.LogInformation(
                    "Removed {Count} expired AI jobs",
                    removed);
            }
        }
    }
}
