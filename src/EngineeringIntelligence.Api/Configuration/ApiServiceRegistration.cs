using System.Diagnostics;
using System.Threading.RateLimiting;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.HealthChecks;
using EngineeringIntelligence.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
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
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
                context.ProblemDetails.Extensions["traceId"] =
                    Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
        });
        services.AddHealthChecks()
            .AddCheck<BedrockReadinessHealthCheck>("bedrock-configuration", tags: ["ready"]);
        services.AddControllers(options =>
        {
            // Existing handlers own field validation and its legacy JSON envelopes.
            options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
            options.Conventions.Add(new DevelopmentOnlyConvention(development));
            options.ModelBinderProviders.Insert(0, new OptionalQueryParameterBinderProvider());
            options.Filters.Add<JsonResponseContentTypeFilter>();
        })
        .AddJsonOptions(options => ConfigureJson(options.JsonSerializerOptions))
        .ConfigureApiBehaviorOptions(options =>
        {
            // Keep empty binding-error/unsupported-media responses and explicit 4xx bodies.
            options.SuppressMapClientErrors = true;
            options.InvalidModelStateResponseFactory = _ => new BadRequestResult();
        });
        services.PostConfigure<MvcOptions>(options =>
        {
            // Minimal API JSON binding accepted application/json and +json, not text/json.
            foreach (var formatter in options.InputFormatters.OfType<SystemTextJsonInputFormatter>())
                formatter.SupportedMediaTypes.Remove("text/json");
        });
        services.AddOpenApi(options => options.AddOperationTransformer((operation, _, _) =>
        {
            // DTO responses use a fixed JSON content type, matching the result filter.
            if (operation.Responses is not null)
                foreach (var response in operation.Responses.Values)
                    if (response.Content?.ContainsKey("application/json") == true)
                    {
                        response.Content.Remove("text/json");
                        response.Content.Remove("text/plain");
                        response.Content.Remove("application/*+json");
                    }
            return Task.CompletedTask;
        }));
        services.ConfigureHttpJsonOptions(options => ConfigureJson(options.SerializerOptions));
        services.AddOptions<ChatModelOptions>().BindConfiguration("Bedrock")
            .Validate(x => !string.IsNullOrWhiteSpace(x.ChatModel), "A chat model is required.").ValidateOnStart();
        if (development) services.AddSingleton<AiFailureSimulator>();
        return services;
    }

    private static void ConfigureJson(System.Text.Json.JsonSerializerOptions options)
        => options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
}
