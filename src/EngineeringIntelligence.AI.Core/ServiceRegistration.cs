using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Core;

public static class ServiceRegistration
{
    public static IServiceCollection AddAiCore(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddOptions<AiResilienceOptions>()
            .BindConfiguration("AiResilience")
            .Validate(
                x => x.MaxRetryAttempts >= 1 && x.BaseDelayMilliseconds >= 0 && x.SamplingDurationSeconds > 0 && x.BreakDurationSeconds > 0,
                "MaxRetryAttempts must be at least 1.")
            .Validate(
                x => x.AttemptTimeoutSeconds > 0 &&
                     x.TotalTimeoutSeconds >= x.AttemptTimeoutSeconds,
                "Invalid timeout configuration.")
            .Validate(
                x => x.MinimumThroughput >= 2 &&
                     x.FailureRatio > 0 &&
                     x.FailureRatio <= 1,
                "Invalid circuit breaker configuration.")
            .ValidateOnStart();
        services
            .AddOptions<ModelRoutingOptions>()
            .BindConfiguration("ModelRouting")
            .Validate(
                options => options.Models.Any(x => x.Enabled),
                "At least one model must be enabled.")
            .Validate(
                options => options.TotalTimeoutSeconds > 0,
                "TotalTimeoutSeconds must be positive.")
            .Validate(
                options => options.Models.All(x =>
                    !string.IsNullOrWhiteSpace(x.Name) &&
                    !string.IsNullOrWhiteSpace(x.ModelId)),
                "Model names and IDs are required.")
            .Validate(
                options => options.Models
                    .Select(x => x.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count() == options.Models.Count,
                "Model names must be unique.")
            .ValidateOnStart();
        services
            .AddOptions<AiCostOptions>()
            .BindConfiguration("AiCostManagement")
            .Validate(x =>
                x.DailyBudgetUsd > 0 &&
                x.MonthlyBudgetUsd > 0 &&
                x.DefaultMaxOutputTokens > 0 &&
                x.Models.Count > 0 &&
                x.Models.All(m =>
                    !string.IsNullOrWhiteSpace(m.ModelId) &&
                    m.InputPricePerMillion > 0 &&
                    m.OutputPricePerMillion >= 0 &&
                    m.InputReservationTokens > 0),
                "Invalid AI cost configuration.")
            .ValidateOnStart();
        services
            .AddOptions<ConversationMemoryOptions>()
            .Bind(
                configuration.GetSection(
                    "ConversationMemory"))
            .Validate(
                options =>
                    options.MaxHistoryMessages >= 2 &&
                    options.MaxHistoryMessages % 2 == 0 &&
                    options.MaxHistoryTokens > 0 &&
                    options.ExpirationMinutes > 0 &&
                    options.MaxSummaryCharacters > 0,
                "Invalid conversation memory configuration.")
            .ValidateOnStart();
        services.AddOptions<AiLimitOptions>().BindConfiguration("AiLimits")
            .Validate(x => x.RequestsPerMinute > 0 && x.MaxConcurrentInvocations > 0 && x.QueueLimit >= 0 && x.QueueTimeoutSeconds > 0,
                "Invalid AI capacity configuration.").ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<AiLimitOptions>>().Value);
        services.AddSingleton<AiConcurrencyLimiter>();
        services.AddSingleton<ModelCatalog>();
        services.AddSingleton<RequestClassifier>();
        services.AddSingleton<ModelRouter>();
        services.AddSingleton<AiCostCalculator>();
        services.AddSingleton<AiOperationObserver>();
        services.AddSingleton<AiMetrics>();
        services.AddSingleton<AiUsageLedger>();
        services.AddSingleton<AiResiliencePipeline>();
        services.AddSingleton<StructuredOutputParser>();
        services.AddSingleton<AiInvocationAccounting>();
        services.AddSingleton<StreamingModelExecutor>();
        services.AddSingleton<ITokenEstimator, TokenEstimator>();
        services.AddSingleton<IConversationContextBuilder, ConversationContextBuilder>();
        services.AddScoped<RoutedChatService>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<IRerankingModel, BedrockRerankingModel>();
        return services;
    }
}
