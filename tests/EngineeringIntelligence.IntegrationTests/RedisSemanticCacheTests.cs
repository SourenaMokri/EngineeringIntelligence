using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using StackExchange.Redis;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class RedisFactAttribute : FactAttribute
{
    public RedisFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("REDIS_CACHE_TEST_CONNECTION")))
            Skip = "Set REDIS_CACHE_TEST_CONNECTION to opt in to isolated-key Redis tests.";
    }
}
public sealed class RedisSemanticCacheTests
{
    [RedisFact]
    public async Task RealRedis_SerializesAndBoundsAliasLifetime()
    {
        using var connection = await ConnectionMultiplexer.ConnectAsync(Environment.GetEnvironmentVariable("REDIS_CACHE_TEST_CONNECTION")!);
        var cache = new RedisExactResponseCache(new Lazy<IConnectionMultiplexer>(() => connection), TimeProvider.System);
        var key = "semantic-cache-tests:" + Guid.NewGuid().ToString("N");
        try
        {
            var now = DateTimeOffset.UtcNow;
            var answer = new CachedAnswer(Guid.NewGuid(), "owner", "scope", 0, "question", "hash", "response", "v1", 256,
                "model", "prompt-v1", "v1", 10, 20, .001m, now, now.AddSeconds(3));
            Assert.Null(await cache.GetAsync(key, default));
            await cache.SetAsync(key, answer, TimeSpan.FromMinutes(30), default);
            Assert.Equal(answer, await cache.GetAsync(key, default));
            var ttl = await connection.GetDatabase().KeyTimeToLiveAsync(key);
            Assert.True(ttl > TimeSpan.Zero && ttl <= TimeSpan.FromSeconds(3));
        }
        finally { await connection.GetDatabase().KeyDeleteAsync(key); }
    }
}
