using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Endpoints;

public static class ChatEndpoints
{
    public static void MapChatEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/ai/chat");
        group.MapPost("/routed",
            async Task<IResult> (
                RoutedChatRequest request,
                RoutedChatService service,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Message))
                {
                    return Results.BadRequest(
                        new { error = "Message is required." });
                }

                if (request.RequiresTools ||
                    request.RequiresImages ||
                    request.RequiresStreaming)
                {
                    return Results.BadRequest(new
                    {
                        error = "This endpoint currently supports text-only chat. " +
                                "Use routing preview to test other capabilities."
                    });
                }

                try
                {
                    var response = await service.ChatAsync(
                        request,
                        cancellationToken);

                    return Results.Ok(response);
                }
                catch (NoEligibleModelException ex)
                {
                    return Results.UnprocessableEntity(
                        new { error = ex.Message });
                }
            })
            .RequireRateLimiting("ai-api");

        group.MapPost("", async Task<IResult> (
            ChatRequest request,
            IChatService chatService,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Prompt))
            {
                return Results.BadRequest(
                    new { Error = "Prompt is required." });
            }

            var response = await chatService.ChatAsync(
                request.Prompt,
                cancellationToken);

            return Results.Ok(response);
        })
        .RequireRateLimiting("ai-api");

        group.MapPost("/stream", async (
            ChatRequest request,
            IChatService chatService,
            HttpContext context,
            ILogger<Program> logger,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Prompt))
            {
                context.Response.StatusCode =
                    StatusCodes.Status400BadRequest;

                await context.Response.WriteAsJsonAsync(
                    new { error = "Prompt is required." },
                    cancellationToken);

                return;
            }

            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers["X-Accel-Buffering"] = "no";

            try
            {
                var stream = chatService.StreamChatAsync(
                    request.Prompt,
                    cancellationToken);

                await foreach (var item in stream)
                {
                    var json = JsonSerializer.Serialize(
                        item,
                        JsonSerializerOptions.Web);

                    await context.Response.WriteAsync(
                        $"event: {item.EventType}\n" +
                        $"data: {json}\n\n",
                        cancellationToken);

                    await context.Response.Body.FlushAsync(
                        cancellationToken);
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation(
                    "Streaming request cancelled by client.");
            }
            catch (AiCapacityExceededException)
                when (!context.Response.HasStarted)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError("Streaming request failed. Type: {ExceptionType}", ex.GetType().Name);

                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode =
                        StatusCodes.Status502BadGateway;

                    await context.Response.WriteAsJsonAsync(
                        new { error = "Bedrock streaming failed." },
                        cancellationToken);

                    return;
                }

                await context.Response.WriteAsync(
                    "event: error\n" +
                    "data: {\"error\":\"Streaming interrupted.\"}\n\n",
                    cancellationToken);

                await context.Response.Body.FlushAsync(
                    cancellationToken);
            }
        })
        .RequireRateLimiting("ai-api");

        group.MapPost("/cached", async (
            ChatRequest request,
            IChatCacheService cacheService,
            ILogger<Program> logger,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Prompt))
            {
                return Results.BadRequest(new
                {
                    error = "Prompt is required."
                });
            }

            if (request.Prompt.Length > 4000)
            {
                return Results.BadRequest(new
                {
                    error = "Prompt exceeds 4000 characters."
                });
            }

            try
            {
                var result = await cacheService.ChatAsync(
                    request.Prompt,
                    cancellationToken);

                return Results.Ok(new
                {
                    response = result.Response,
                    cached = result.Cached
                });
            }
            catch (InvalidOperationException ex)
            {
                logger.LogWarning("Cached chat request failed. Type: {ExceptionType}", ex.GetType().Name);

                return Results.Problem(
                    detail: "A complete response could not be generated.",
                    statusCode: StatusCodes.Status502BadGateway);
            }
        })
        .RequireRateLimiting("ai-api");

        group.MapPost(
            "/tools",
            async (
                ToolChatRequest request,
                IChatService chatService,
                CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(request.Message))
                {
                    return Results.BadRequest(new
                    {
                        Error = "Message is required."
                    });
                }

                if (request.Message.Length > 4000)
                {
                    return Results.BadRequest(new
                    {
                        Error = "Message cannot exceed 4000 characters."
                    });
                }

                try
                {
                    var response =
                        await chatService.ChatWithToolsAsync(
                            request.Message,
                            cancellationToken);

                    return Results.Ok(response);
                }
                catch (InvalidOperationException)
                {
                    return Results.Problem(
                        title: "AI processing failed",
                        detail: "The tool interaction could not be completed.",
                        statusCode: StatusCodes.Status502BadGateway);
                }
            })
            .RequireRateLimiting("ai-api")
            .WithName("ChatWithTools")
            .WithTags("AI");

    }
}
