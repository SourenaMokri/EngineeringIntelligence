using System.Threading.RateLimiting;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api;

public static class ApiServiceRegistration
{
    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration configuration, bool development)
    {
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<AiLimitOptions>>((options, limitOptions) =>
        {
            var limits = limitOptions.Value;
            options.RejectionStatusCode =
                StatusCodes.Status429TooManyRequests;

            options.AddTokenBucketLimiter("ai-api", limiter =>
            {
                limiter.TokenLimit = limits.RequestsPerMinute;

                limiter.TokensPerPeriod =
                    limits.RequestsPerMinute;

                limiter.ReplenishmentPeriod =
                    TimeSpan.FromMinutes(1);

                limiter.AutoReplenishment = true;

                limiter.QueueLimit = 0;

                limiter.QueueProcessingOrder =
                    QueueProcessingOrder.OldestFirst;
            });

            options.OnRejected = async (context, ct) =>
            {
                AiCapacityMetrics.RateLimitRejections.Add(1);

                if (context.Lease.TryGetMetadata(
                        MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers["Retry-After"] =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString();
                }

                await context.HttpContext.Response.WriteAsJsonAsync(
                    new
                    {
                        error = "rate_limit_exceeded",
                        message = "Too many AI requests."
                    },
                    ct);
            };
        });

        services.AddExceptionHandler<AiExceptionHandler>();
        services.AddProblemDetails();
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter()));
        services.AddOptions<ChatModelOptions>().BindConfiguration("Bedrock")
            .Validate(x => !string.IsNullOrWhiteSpace(x.ChatModel), "A chat model is required.").ValidateOnStart();
        if (development) services.AddSingleton<AiFailureSimulator>();
        return services;
    }
}
