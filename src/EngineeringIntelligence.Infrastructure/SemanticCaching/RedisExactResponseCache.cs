using System.Text.Json;
using EngineeringIntelligence.Application;
using StackExchange.Redis;

namespace EngineeringIntelligence.Infrastructure;

public sealed class RedisExactResponseCache(Lazy<IConnectionMultiplexer> redis, TimeProvider time) : IExactResponseCache
{
    public async Task<CachedAnswer?> GetAsync(string key, CancellationToken token)
    {
        var value = await redis.Value.GetDatabase().StringGetAsync(key).WaitAsync(token);
        return value.IsNullOrEmpty ? null : JsonSerializer.Deserialize<CachedAnswer>(value.ToString());
    }
    public async Task SetAsync(string key, CachedAnswer answer, TimeSpan ttl, CancellationToken token)
    {
        var remaining = answer.ExpiresAt - time.GetUtcNow();
        if (remaining < ttl) ttl = remaining;
        if (ttl <= TimeSpan.Zero) return;
        await redis.Value.GetDatabase().StringSetAsync(key, JsonSerializer.Serialize(answer), ttl).WaitAsync(token);
    }
}
