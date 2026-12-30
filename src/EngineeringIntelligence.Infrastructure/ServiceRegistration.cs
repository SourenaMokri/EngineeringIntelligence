using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using StackExchange.Redis;

namespace EngineeringIntelligence.Infrastructure;

public static class ServiceRegistration
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();
        services.AddSingleton<IConnectionMultiplexer>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<SemanticCacheOptions>>().Value;
            var redis = ConfigurationOptions.Parse(settings.RedisConnection);
            redis.AbortOnConnectFail = false;
            redis.ConnectRetry = 0;
            redis.ConnectTimeout = settings.InfrastructureTimeoutMilliseconds;
            redis.AsyncTimeout = settings.InfrastructureTimeoutMilliseconds;
            redis.BacklogPolicy = BacklogPolicy.FailFast;
            return ConnectionMultiplexer.Connect(redis);
        });
        services.AddSingleton(sp => new Lazy<IConnectionMultiplexer>(sp.GetRequiredService<IConnectionMultiplexer>));
        services.AddSingleton<IExactResponseCache, RedisExactResponseCache>();
        services.AddScoped<ISemanticCacheRepository, PostgresSemanticCacheRepository>();
        services.AddScoped<ICacheIdentityContext, DevelopmentCacheIdentityContext>();
        services.AddScoped<ICacheContextResolver, CacheContextResolver>();
        services.AddSingleton<ISemanticCacheEvaluationDataset, FileSemanticCacheEvaluationDataset>();
        services.AddSingleton<ISemanticCachePromptProvider>(sp => (FilePromptProvider)sp.GetRequiredService<IPromptProvider>());
        services.AddDbContext<SemanticCacheDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), db => db.UseVector()));
        services.AddHostedService<CacheCleanupBackgroundService>();
        services.AddSingleton<IEvaluationDatasetStore, FileEvaluationDatasetStore>();
        services.AddOptions<HybridSearchOptions>().BindConfiguration(HybridSearchOptions.SectionName)
            .Validate(o => o.RrfK > 0 && o.CandidateMultiplier is >= 1 and <= 100 && o.MaxCandidates >= 20 && o.MaxCandidates <= CandidateRetrievalLimits.Maximum
                && o.BranchTimeoutSeconds is >= 1 and <= 120 && double.IsFinite(o.SemanticWeight) && double.IsFinite(o.KeywordWeight)
                && o.SemanticWeight > 0 && o.KeywordWeight > 0, "Invalid hybrid search configuration.")
            .ValidateOnStart();
        services.AddScoped<ISemanticRetriever, SemanticRetriever>();
        services.AddScoped<IKeywordRetriever, KeywordRetriever>();
        services.AddOptions<KeywordSearchOptions>().BindConfiguration(KeywordSearchOptions.SectionName)
            .Validate(x => x.MaxTopK is >= 1 and <= 100, "KeywordSearch MaxTopK must be between 1 and 100.")
            .Validate(x => x.DefaultTopK >= 1 && x.DefaultTopK <= x.MaxTopK, "KeywordSearch DefaultTopK must be within MaxTopK.")
            .Validate(x => x.MaxQueryLength is >= 1 and <= 10000, "KeywordSearch MaxQueryLength must be between 1 and 10000.")
            .ValidateOnStart();
        services.AddScoped<IKeywordSearchStore, PostgresKeywordRetriever>();
        services.AddOptions<VectorSearchOptions>().BindConfiguration(VectorSearchOptions.SectionName)
            .Validate(x => x.HnswEfSearch is >= 1 and <= 1000, "VectorSearch HnswEfSearch must be between 1 and 1000.")
            .Validate(x => x.MaxTopK is >= 1 and <= 1000, "VectorSearch MaxTopK must be between 1 and 1000.")
            .Validate(x => x.HnswIterativeScan is "off" or "strict_order", "VectorSearch HnswIterativeScan must be off or strict_order.")
            .ValidateOnStart();
        services.AddSingleton<IConversationStore, InMemoryConversationStore>();
        services.AddSingleton<NpgsqlDataSource>(_ =>
        {
            var connectionString = configuration.GetConnectionString("VectorDatabase")
                ?? throw new InvalidOperationException("VectorDatabase connection string is missing.");
            var builder = new NpgsqlDataSourceBuilder(connectionString);
            builder.UseVector();
            return builder.Build();
        });
        services.AddScoped<ITenantContext, DevelopmentTenantContext>();
        services.AddScoped<IVectorStore, PostgresVectorStore>();
        services.AddScoped<PostgresEmbeddingVersionRepository>();
        services.AddScoped<IEmbeddingVersionRepository>(sp => sp.GetRequiredService<PostgresEmbeddingVersionRepository>());
        services.AddScoped<IEmbeddingIndexStore>(sp => sp.GetRequiredService<PostgresEmbeddingVersionRepository>());
        services.AddScoped<IVersionedEmbeddingRepository, PostgresVersionedEmbeddingRepository>();
        services.AddSingleton<IPromptProvider, FilePromptProvider>();
        services.AddScoped<IChatCacheService, ChatCacheService>();
        services.AddSingleton<EngineeringTools>();
        services.AddScoped<IToolExecutor, EngineeringToolExecutor>();
        services.AddOptions<AiJobOptions>().BindConfiguration("AiJobs")
            .Validate(x => x.QueueCapacity > 0, "AI job queue capacity must be positive.").ValidateOnStart();
        services.AddSingleton<IAiJobStore, AiJobStore>();
        services.AddSingleton<IAiJobQueue>(sp => new AiJobQueue(sp.GetRequiredService<IOptions<AiJobOptions>>().Value.QueueCapacity));
        services.AddHostedService<AiJobWorker>();
        services.AddHostedService<AiJobCleanupWorker>();
        services.AddHostedService<ReindexWorker>();
        services.AddHostedService<CapacityMetricsRegistration>();
        return services;
    }
}
