using EngineeringIntelligence.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Infrastructure;

public sealed class ReindexWorker(IServiceScopeFactory scopes, IOptions<EmbeddingVersioningOptions> options,
    ILogger<ReindexWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<IEmbeddingIndexStore>();
                var job = await store.ClaimAsync(Guid.NewGuid(), options.Value.LeaseSeconds, stoppingToken);
                if (job is null) { await Task.Delay(TimeSpan.FromSeconds(options.Value.PollSeconds), stoppingToken); continue; }
                EmbeddingVersionTelemetry.Recoveries.Add(1);
                using var processing = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var heartbeat = Heartbeat(store, job, processing, stoppingToken);
                try { await scope.ServiceProvider.GetRequiredService<ReindexJobProcessor>().ProcessAsync(job, processing.Token); }
                catch (OperationCanceledException) when (processing.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    await store.EndAsync(job, "Failed", ex.GetType().Name, stoppingToken);
                    logger.LogError("Re-index job failed. JobId: {JobId}, ErrorType: {ErrorType}", job.Id, ex.GetType().Name);
                }
                finally { processing.Cancel(); try { await heartbeat; } catch (OperationCanceledException) { } }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning("Re-index worker is unavailable. ErrorType: {ErrorType}", ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(options.Value.PollSeconds), stoppingToken);
            }
        }
    }

    private async Task Heartbeat(IEmbeddingIndexStore store, ReindexLease job, CancellationTokenSource processing, CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.Value.LeaseSeconds / 3)), processing.Token);
                if (!await store.RenewAsync(job, options.Value.LeaseSeconds, processing.Token)) { processing.Cancel(); return; }
            }
        }
        catch (OperationCanceledException) when (processing.IsCancellationRequested || stoppingToken.IsCancellationRequested) { }
        catch { processing.Cancel(); }
    }
}
