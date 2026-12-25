using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("");
        group.MapGet("/health", () => Results.Ok(
            new { Status = "Healthy" }));

    }
}
