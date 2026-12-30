using EngineeringIntelligence.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Infrastructure;

public sealed class CacheCleanupBackgroundService(IServiceScopeFactory scopes, IOptions<SemanticCacheOptions> options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.CleanupIntervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await using var scope = scopes.CreateAsyncScope();
            var guard = scope.ServiceProvider.GetRequiredService<CacheInfrastructureGuard>();
            var repository = scope.ServiceProvider.GetRequiredService<ISemanticCacheRepository>();
            var result = await guard.RunAsync("cleanup", ct => repository.CleanupAsync(options.Value.CleanupBatchSize, ct), stoppingToken);
            if (result.Success) CacheMetrics.Cleanup.Add(result.Value);
            var count = await guard.RunAsync("entry.count", async ct =>
            {
                await using var command = scope.ServiceProvider.GetRequiredService<Npgsql.NpgsqlDataSource>().CreateCommand(
                    "SELECT count(*) FROM semantic_cache_entries e JOIN semantic_cache_generations g USING(owner_hash) WHERE expires_at>now() AND e.generation=g.generation");
                return (long)(await command.ExecuteScalarAsync(ct))!;
            }, stoppingToken);
            if (count.Success) CacheMetrics.SetEntryCount(count.Value);
        }
    }
}
