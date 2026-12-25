using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Api.Endpoints;

public static class AiJobEndpoints
{
    public static IEndpointRouteBuilder MapAiJobEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/ai/jobs")
            .WithTags("AI Jobs");

        group.MapPost("", SubmitJob)
            .RequireRateLimiting("ai-api");

        group.MapGet("/{jobId:guid}", GetJob);

        group.MapGet("/{jobId:guid}/result", GetResult);

        group.MapDelete("/{jobId:guid}", CancelJob);

        return app;
    }

    private static IResult SubmitJob(
        RoutedChatRequest request,
        AiJobService jobs,
        HttpContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return Results.BadRequest(new
            {
                error = "Message is required."
            });
        }

        if (request.RequiresStreaming)
        {
            return Results.BadRequest(new
            {
                error = "Background jobs return a complete response."
            });
        }

        var job = jobs.Submit(request);

        if (job is null)
        {

            context.Response.Headers["Retry-After"] = "5";

            return Results.Json(
                new
                {
                    error = "AI job queue is full.",
                    retryAfterSeconds = 5
                },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var statusUrl = $"/api/ai/jobs/{job.JobId}";

        return Results.Accepted(
            statusUrl,
            new
            {
                jobId = job.JobId,
                status = job.GetSnapshot().Status,
                createdAt = job.CreatedAt,
                statusUrl,
                resultUrl = $"{statusUrl}/result"
            });
    }

    private static IResult GetJob(
        Guid jobId,
        IAiJobStore store)
    {
        var job = store.Get(jobId);

        if (job is null)
        {
            return Results.NotFound(new
            {
                error = "Job not found or expired."
            });
        }

        return Results.Ok(job.GetSnapshot());
    }

    private static IResult GetResult(
        Guid jobId,
        IAiJobStore store)
    {
        var job = store.Get(jobId);

        if (job is null)
        {
            return Results.NotFound(new
            {
                error = "Job not found or expired."
            });
        }

        var snapshot = job.GetSnapshot();

        return snapshot.Status switch
        {
            nameof(AiJobStatus.Completed) =>
                Results.Ok(new
                {
                    jobId,
                    status = snapshot.Status,
                    durationMs = snapshot.DurationMs,
                    result = job.GetResult()
                }),

            nameof(AiJobStatus.Failed) =>
                Results.Conflict(new
                {
                    jobId,
                    status = snapshot.Status,
                    error = snapshot.Error
                }),

            nameof(AiJobStatus.Cancelled) =>
                Results.Conflict(new
                {
                    jobId,
                    status = snapshot.Status,
                    error = "Job was cancelled."
                }),

            _ => Results.Accepted(
                $"/api/ai/jobs/{jobId}",
                snapshot)
        };
    }

    private static async Task<IResult> CancelJob(
        Guid jobId,
        IAiJobStore store)
    {
        var job = store.Get(jobId);

        if (job is null)
        {
            return Results.NotFound(new
            {
                error = "Job not found or expired."
            });
        }

        if (!await job.CancelAsync())
        {
            return Results.Conflict(new
            {
                error = "Job is already in a terminal state.",
                status = job.GetSnapshot().Status
            });
        }

        return Results.Ok(job.GetSnapshot());
    }
}
