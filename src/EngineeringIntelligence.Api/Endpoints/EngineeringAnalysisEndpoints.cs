using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Endpoints;

public static class EngineeringAnalysisEndpoints
{
    public static void MapEngineeringAnalysisEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/engineering");
        group.MapPost("/analyse",
            async (
                EngineeringAnalysisRequest request,
                IEngineeringAnalysisWorkflow workflow,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Transcript))
                {
                    return Results.BadRequest(new
                    {
                        Error = "Transcript is required."
                    });
                }

                if (!Enum.IsDefined(request.Mode))
                {
                    return Results.BadRequest(new
                    {
                        Error = "Invalid analysis mode."
                    });
                }

                var result = await workflow.ExecuteAsync(
                    request,
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireRateLimiting("ai-api");

    }
}
