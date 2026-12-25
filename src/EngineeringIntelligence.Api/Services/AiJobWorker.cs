using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public sealed class AiJobWorker(
    AiJobQueue queue,
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<AiJobWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        var workerCount = Math.Clamp(
            configuration.GetValue<int>(
                "AiJobs:WorkerCount", 2),
            1,
            20);

        var workers = Enumerable.Range(1, workerCount)
            .Select(workerId =>
                ProcessJobsAsync(workerId, stoppingToken));

        await Task.WhenAll(workers);
    }

    private async Task ProcessJobsAsync(
        int workerId,
        CancellationToken stoppingToken)
    {
        await foreach (var job in
            queue.ReadAllAsync(stoppingToken))
        {
            if (!job.TryStart())
                continue;

            logger.LogInformation(
                "Worker {WorkerId} started AI job {JobId}",
                workerId,
                job.JobId);

            using var linkedCts =
                CancellationTokenSource
                    .CreateLinkedTokenSource(
                        stoppingToken,
                        job.CancellationToken);

            var timeoutSeconds = Math.Clamp(
                configuration.GetValue<int>(
                    "AiJobs:TimeoutSeconds", 120),
                1,
                3600);

            linkedCts.CancelAfter(
                TimeSpan.FromSeconds(timeoutSeconds));

            try
            {
                await using var scope =
                    scopeFactory.CreateAsyncScope();

                var chatService = scope.ServiceProvider
                    .GetRequiredService<RoutedChatService>();

                var delay = configuration.GetValue<int>(
                    "AiJobs:SimulatedDelaySeconds", 0);

                if (delay > 0)
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(delay),
                        linkedCts.Token);
                }

                var capacityRetryAttempts = Math.Clamp(
                    configuration.GetValue<int>(
                        "AiJobs:CapacityRetryAttempts", 3),
                    0,
                    10);
                var capacityRetryDelay = TimeSpan.FromSeconds(Math.Clamp(
                    configuration.GetValue<int>(
                        "AiJobs:CapacityRetryDelaySeconds", 2),
                    1,
                    60));

                RoutedChatResponse response;

                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        response = await chatService.ChatAsync(
                            job.Request,
                            linkedCts.Token);
                        break;
                    }
                    catch (AiCapacityExceededException)
                        when (attempt < capacityRetryAttempts)
                    {
                        logger.LogWarning(
                            "AI job {JobId} deferred for capacity. " +
                            "Retry {Retry} of {MaxRetries} after {Delay} seconds",
                            job.JobId,
                            attempt + 1,
                            capacityRetryAttempts,
                            capacityRetryDelay.TotalSeconds);

                        await Task.Delay(capacityRetryDelay, linkedCts.Token);
                    }
                }

                linkedCts.Token.ThrowIfCancellationRequested();

                job.Complete(response);

                var snapshot = job.GetSnapshot();

                logger.LogInformation(
                    "AI job {JobId} ended with {Status} in {Duration} ms",
                    job.JobId,
                    snapshot.Status,
                    snapshot.DurationMs);
            }
            catch (OperationCanceledException)
                when (job.CancellationToken.IsCancellationRequested)
            {
                logger.LogInformation(
                    "AI job {JobId} cancelled by user",
                    job.JobId);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                await job.CancelAsync();

                logger.LogInformation(
                    "AI job {JobId} stopped during shutdown",
                    job.JobId);
            }
            catch (OperationCanceledException)
                when (linkedCts.IsCancellationRequested)
            {
                job.Fail("AI job exceeded the processing timeout.");

                logger.LogWarning(
                    "AI job {JobId} timed out",
                    job.JobId);
            }
            catch (AiCapacityExceededException)
            {
                job.Fail("ai_capacity_exceeded");

                logger.LogWarning(
                    "AI job {JobId} exhausted capacity retries",
                    job.JobId);
            }
            catch (AiBudgetExceededException ex)
            {
                AiTelemetry.RecordBudgetRejection(ex.Simulated);
                job.Fail("ai_budget_exceeded");

                logger.LogWarning(
                    "AI job {JobId} exceeded the {Period} budget",
                    job.JobId,
                    ex.Period);
            }
            catch (Exception ex)
            {
                job.Fail("AI processing failed.");

                logger.LogError(
                    ex,
                    "AI job {JobId} failed",
                    job.JobId);
            }
        }
    }
}
