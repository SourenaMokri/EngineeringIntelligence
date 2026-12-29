using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public static class ServiceRegistration
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(new ChatToolConfiguration(EngineeringToolDefinitions.Create(), OperationsChatPrompts.SystemPrompt, OperationsChatPrompts.DefaultSystemInstructions));
        services.AddScoped<AiJobService>();
        services.AddScoped<IEngineeringAnalysisWorkflow, EngineeringAnalysisWorkflow>();
        services.AddScoped<IEmbeddingComparisonService, EmbeddingComparisonService>();
        services.AddScoped<ISemanticSearchService, SemanticSearchService>();
        services.AddScoped<IKeywordSearchService, KeywordSearchService>();
        services.AddSingleton<IRankFusionService, ReciprocalRankFusionService>();
        services.AddScoped<IHybridSearchService, HybridSearchService>();
        services.AddScoped<IMeetingSummaryService, MeetingSummaryService>();
        services.AddScoped<StructuredMeetingService>();
        services.AddSingleton<MeetingSummaryValidator>();
        services.AddScoped<IConversationService, ConversationService>();
        services.AddScoped<IConversationSummarizer, ConversationSummarizer>();
        return services;
    }
}
