using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Endpoints;

public static class RoutingEndpoints
{
    public static void MapRoutingEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/ai");
        group.MapGet("/models",
            (ModelCatalog catalog) =>
            {
                return Results.Ok(catalog.GetAll());
            });

        group.MapPost("/routing/preview",
            IResult (RoutedChatRequest request,
                     ModelRouter router) =>
            {
                if (string.IsNullOrWhiteSpace(request.Message))
                {
                    return Results.BadRequest(
                        new { error = "Message is required." });
                }

                try
                {
                    return Results.Ok(router.Route(request));
                }
                catch (NoEligibleModelException ex)
                {
                    return Results.UnprocessableEntity(
                        new { error = ex.Message });
                }
            });

        if (app.Environment.IsDevelopment())
        {
            group.MapPost("/routing/simulate-fallback",
                async Task<IResult> (
                    RoutedChatRequest request,
                    RoutedChatService service,
                    IOptions<ModelRoutingOptions> options,
                    CancellationToken cancellationToken) =>
                {
                    if (!options.Value.SimulationMode)
                    {
                        return Results.BadRequest(new
                        {
                            error = "Simulation mode must be enabled."
                        });
                    }

                    if (string.IsNullOrWhiteSpace(request.Message))
                    {
                        return Results.BadRequest(new
                        {
                            error = "Message is required."
                        });
                    }

                    try
                    {
                        var response = await service.ChatAsync(
                            request,
                            cancellationToken,
                            simulatePrimaryFailure: true);

                        return Results.Ok(response);
                    }
                    catch (NoEligibleModelException ex)
                    {
                        return Results.UnprocessableEntity(
                            new { error = ex.Message });
                    }
                });
        }

    }
}
