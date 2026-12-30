namespace EngineeringIntelligence.IntegrationTests;

public sealed class CacheInfrastructureFactAttribute : FactAttribute
{
    public CacheInfrastructureFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VECTOR_DATABASE_TEST_CONNECTION"))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("REDIS_CACHE_TEST_CONNECTION")))
            Skip = "Set VECTOR_DATABASE_TEST_CONNECTION and REDIS_CACHE_TEST_CONNECTION for the real cache HTTP workflow with fake Bedrock.";
    }
}
