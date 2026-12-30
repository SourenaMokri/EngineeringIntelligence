using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class CacheInfrastructureGuard(IOptions<SemanticCacheOptions> options)
{
    public async Task<(bool Success, T? Value)> RunAsync<T>(string operation, Func<CancellationToken, Task<T>> action, CancellationToken token)
    {
        using var activity = AiTelemetry.ActivitySource.StartActivity("cache." + operation);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(options.Value.InfrastructureTimeoutMilliseconds);
        try { return (true, await action(timeout.Token)); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            CacheMetrics.Errors.Add(1, new KeyValuePair<string, object?>("operation", operation));
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error);
            return (false, default);
        }
    }
}
