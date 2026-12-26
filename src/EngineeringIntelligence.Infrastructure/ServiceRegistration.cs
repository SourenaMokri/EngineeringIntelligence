using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Infrastructure;

public static class ServiceRegistration
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMemoryCache();
        services.AddSingleton<IConversationStore, InMemoryConversationStore>();
        services.AddSingleton<IVectorStore, InMemoryVectorStore>();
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
        services.AddHostedService<CapacityMetricsRegistration>();
        return services;
    }
}
