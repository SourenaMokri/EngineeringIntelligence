using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Endpoints;

public static class MeetingsEndpoints
{
    public static void MapMeetingsEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/meetings");
        group.MapPost(
            "/summarise",
            async (
                MeetingSummaryRequest request,
                IMeetingSummaryService service,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Transcript))
                {
                    return Results.BadRequest(new
                    {
                        Error = "Meeting transcript is required."
                    });
                }

                if (request.Transcript.Length > 20_000)
                {
                    return Results.BadRequest(new
                    {
                        Error = "Transcript exceeds 20,000 characters."
                    });
                }

                if (request.PromptVersion is not ("v1" or "v2"))
                {
                    return Results.BadRequest(new
                    {
                        Error = "Supported versions are v1 and v2."
                    });
                }

                var response = await service.SummariseAsync(
                    request,
                    cancellationToken);

                return Results.Ok(response);
            })
            .RequireRateLimiting("ai-api")
            .WithName("SummariseMeeting")
            .WithTags("Meetings");

        group.MapPost(
            "/summarise/structured",
            async (
                StructuredMeetingRequest request,
                StructuredMeetingService service,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Transcript))
                {
                    return Results.BadRequest(new
                    {
                        error = "Transcript is required."
                    });
                }

                try
                {
                    var result = await service.SummariseAsync(
                        request.Transcript,
                        cancellationToken);

                    return Results.Ok(result);
                }
                catch (System.Text.Json.JsonException)
                {
                    return Results.Problem(
                        title: "Invalid model output",
                        detail: "The model returned an invalid JSON contract.",
                        statusCode: StatusCodes.Status502BadGateway);
                }
                catch (InvalidDataException)
                {
                    return Results.Problem(
                        title: "Output validation failed",
                        detail: "The generated summary failed validation.",
                        statusCode: StatusCodes.Status502BadGateway);
                }
            })
            .RequireRateLimiting("ai-api")
            .WithName("SummariseMeetingStructured")
            .WithTags("Meetings");

    }
}
