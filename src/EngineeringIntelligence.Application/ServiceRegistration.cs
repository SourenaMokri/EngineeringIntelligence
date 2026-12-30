using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public static class ServiceRegistration
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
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
