using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Endpoints;

public static class DiagnosticsEndpoints
{
    public static void MapDiagnosticsEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api");
        if (app.Environment.IsDevelopment())
        {
            group.MapGet("/ai/limits/status",
                (AiConcurrencyLimiter limiter) =>
                {
                    var statistics = limiter.GetStatistics();

                    return Results.Ok(new
                    {
                        availablePermits =
                            statistics?.CurrentAvailablePermits,

                        queuedRequests =
                            statistics?.CurrentQueuedCount,

                        successfulLeases =
                            statistics?.TotalSuccessfulLeases,

                        failedLeases =
                            statistics?.TotalFailedLeases
                    });
                });

            group.MapPost("/ai/limits/concurrency-test",
                async (
                    AiConcurrencyLimiter limiter,
                    CancellationToken cancellationToken) =>
                {
                    using var lease =
                        await limiter.AcquireAsync(
                            cancellationToken);

                    await Task.Delay(
                        TimeSpan.FromSeconds(8),
                        cancellationToken);

                    return Results.Ok(new
                    {
                        message = "AI invocation completed"
                    });
                });
        }

        if (app.Environment.IsDevelopment())
        {
            group.MapPost("/ai/limits/test", () =>
            {
                return Results.Ok(new
                {
                    message = "Request accepted"
                });
            })
            .RequireRateLimiting("ai-api");
        }

        if (app.Environment.IsDevelopment())
        {
            group.MapPost(
                "/ai/resilience/simulate/{scenario}",
                async (
                    string scenario,
                    AiFailureSimulator simulator,
                    CancellationToken cancellationToken) =>
                {
                    var result = await simulator.RunAsync(
                        scenario.ToLowerInvariant(),
                        cancellationToken);

                    return Results.Ok(result);
                });
        }

        if (app.Environment.IsDevelopment())
        {
            group.MapGet(
                "/debug/meeting-schema",
                (StructuredOutputParser parser) =>
                {
                    var schema = parser
                        .GenerateSchema<StructuredMeetingSummary>();

                    return Results.Content(
                        schema,
                        "application/schema+json");
                });
        }

    }
}
