using EngineeringIntelligence.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
namespace EngineeringIntelligence.Infrastructure;

public sealed class AiJobCleanupWorker(
    IAiJobStore store,
    IOptions<AiJobOptions> options,
    ILogger<AiJobCleanupWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(
            TimeSpan.FromMinutes(1));

        try
        {
            while (await timer.WaitForNextTickAsync(
                stoppingToken))
            {
                var retentionMinutes = Math.Max(
                    1,
                    options.Value.RetentionMinutes);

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
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Cancellation of the timer is expected when the host shuts down.
        }
    }
}
