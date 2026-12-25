using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Services;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Endpoints;

public static class AiUsageEndpoints
{
    public static void MapAiUsageEndpoints(
        this WebApplication app)
    {
        var group = app.MapGroup("/api/ai/usage");

        group.MapGet("/summary", (
            AiUsageLedger ledger,
            bool? simulated) =>
        {
            return Results.Ok(
                ledger.GetReport(simulated ?? false));
        });

        group.MapGet("/records", (
            AiUsageLedger ledger,
            bool? simulated,
            int? limit) =>
        {
            return Results.Ok(
                ledger.GetRecords(
                    simulated ?? false,
                    limit ?? 100));
        });

        group.MapGet("/pricing", (
            IOptions<AiCostOptions> options) =>
        {
            return Results.Ok(options.Value.Models);
        });
    }
}
