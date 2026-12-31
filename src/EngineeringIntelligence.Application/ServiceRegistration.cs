using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public static class ServiceRegistration
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddOptions<RagOptions>().BindConfiguration(RagOptions.SectionName)
            .Validate(o => o.IsValid(), "Invalid RAG configuration.").ValidateOnStart();
        services.AddScoped<IRagRetriever, RagRetriever>();
        services.AddScoped<IRagContextBuilder, RagContextBuilder>();
        services.AddSingleton<IRagPromptBuilder, RagPromptBuilder>();
        services.AddScoped<IRagOrchestrator, RagOrchestrator>();
        services.AddOptions<SemanticCacheOptions>().BindConfiguration(SemanticCacheOptions.SectionName)
            .Validate(o => o.IsValid(), "Invalid semantic cache configuration.").ValidateOnStart();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICacheKeyGenerator, CacheKeyGenerator>();
        services.AddSingleton<ICacheEligibilityPolicy, CacheEligibilityPolicy>();
        services.AddSingleton<ISemanticMatchValidator, SemanticMatchValidator>();
        services.AddSingleton<CacheRequestCoordinator>();
        services.AddSingleton<CacheInfrastructureGuard>();
        services.AddScoped<ISemanticCacheService, SemanticCacheService>();
        services.AddScoped<SemanticCacheEvaluationService>();
        services.AddOptions<RetrievalQualityGates>()
            .BindConfiguration(RetrievalQualityGates.SectionName)
            .Validate(gates => gates.IsValid(), "Invalid retrieval quality gates configuration.")
            .ValidateOnStart();
        services.AddOptions<RetrievalEvaluationOptions>()
            .BindConfiguration(RetrievalEvaluationOptions.SectionName)
            .Configure<IOptions<RetrievalQualityGates>>((options, gates) => options.QualityGates = gates.Value)
            .Validate(options => options.IsValid(), "Invalid retrieval evaluation configuration.")
            .ValidateOnStart();
        services.AddSingleton(new ChatToolConfiguration(EngineeringToolDefinitions.Create(), OperationsChatPrompts.SystemPrompt, OperationsChatPrompts.DefaultSystemInstructions));
        services.AddScoped<AiJobService>();
        services.AddScoped<IEngineeringAnalysisWorkflow, EngineeringAnalysisWorkflow>();
        services.AddScoped<IEmbeddingComparisonService, EmbeddingComparisonService>();
        services.AddScoped<ISemanticSearchService, SemanticSearchService>();
        services.AddScoped<IEmbeddingVersionResolver, EmbeddingVersionResolver>();
        services.AddSingleton<IContentHashService, ContentHashService>();
        services.AddScoped<VersionedIndexingService>();
        services.AddScoped<EmbeddingRetrievalContext>();
        services.AddSingleton<EmbeddingChunker>();
        services.AddScoped<ReindexJobProcessor>();
        services.AddScoped<EmbeddingVersionComparisonService>();
        services.AddOptions<EmbeddingVersioningOptions>().BindConfiguration(EmbeddingVersioningOptions.SectionName)
            .PostConfigure(o => { if (o.RequiredStrategies.Length == 0) o.RequiredStrategies = ["semantic", "hybrid", "reranked"]; })
            .Validate(o => o.BatchSize is >= 1 and <= 1000 && o.Concurrency is >= 1 and <= 20 && o.PollSeconds is >= 1 and <= 60
                && o.LeaseSeconds is >= 30 and <= 3600 && o.MaxReconciliationPasses is >= 1 and <= 100
                && o.RequiredStrategies.Length > 0 && o.RequiredStrategies.Distinct(StringComparer.OrdinalIgnoreCase).Count() == o.RequiredStrategies.Length
                && o.RequiredStrategies.All(s => s is "semantic" or "keyword" or "hybrid" or "reranked"), "Invalid embedding versioning options.")
            .ValidateOnStart();
        services.AddScoped<IRetrievalStrategy, SemanticSearchStrategy>();
        services.AddScoped<IRetrievalStrategy, KeywordSearchStrategy>();
        services.AddScoped<IRetrievalStrategy, HybridSearchStrategy>();
        services.AddScoped<IRetrievalStrategy, RerankedSearchStrategy>();
        services.AddScoped<RetrievalEvaluationService>();
        services.AddScoped<IKeywordSearchService, KeywordSearchService>();
        services.AddSingleton<IRankFusionService, ReciprocalRankFusionService>();
        services.AddScoped<IHybridSearchService, HybridSearchService>();
        services.AddKeyedScoped<IReranker, KeywordReranker>(RerankerType.Keyword);
        services.AddKeyedScoped<IReranker, BedrockLlmReranker>(RerankerType.Bedrock);
        services.AddScoped<RerankingService>();
        services.AddScoped<IMeetingSummaryService, MeetingSummaryService>();
        services.AddScoped<StructuredMeetingService>();
        services.AddSingleton<MeetingSummaryValidator>();
        services.AddScoped<IConversationService, ConversationService>();
        services.AddScoped<IConversationSummarizer, ConversationSummarizer>();
        return services;
    }
}
