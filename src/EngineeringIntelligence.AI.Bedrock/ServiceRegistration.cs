using Amazon;
using Amazon.BedrockRuntime;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Bedrock;

public static class ServiceRegistration
{
    internal const string EmbeddingPipelineKey = "bedrock-titan-embeddings";

    public static IServiceCollection AddBedrockProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddOptions<BedrockOptions>()
            .BindConfiguration(BedrockOptions.SectionName)
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.Region),
                "Bedrock region is required.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.ChatModel),
                "Bedrock model is required.")
            .Validate(
                options => options.EmbeddingDimensions is 256 or 512 or 1024,
                "Bedrock embedding dimensions must be 256, 512 or 1024.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.EmbeddingModel),
                "Bedrock embedding model is required.")
            .ValidateOnStart();
        services.AddSingleton<IAmazonBedrockRuntime>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<BedrockOptions>>().Value;
            return new AmazonBedrockRuntimeClient(new AmazonBedrockRuntimeConfig
            {
                RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region),
                MaxErrorRetry = 0
            });
        });
        services.AddSingleton<MeteredBedrockExecutor>();
        services.AddSingleton<IResilientBedrockInvoker, ResilientBedrockInvoker>();
        services.AddSingleton<IModelInvoker, BedrockModelInvoker>();
        services.AddSingleton<ModelInvokerRegistry>();
        services.AddSingleton<IModelInvokerRegistry>(sp => sp.GetRequiredService<ModelInvokerRegistry>());
        services.AddKeyedSingleton<AiResiliencePipeline>(EmbeddingPipelineKey, (sp, _) => new AiResiliencePipeline(
            sp.GetRequiredService<IOptions<AiResilienceOptions>>(), sp.GetRequiredService<ILogger<AiResiliencePipeline>>()));
        services.AddScoped<IEmbeddingService, TitanEmbeddingService>();
        return services;
    }
}
