using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/ai/chat")]
[EnableRateLimiting("ai-api")]
public sealed class ChatController(
    IChatService chatService,
    RoutedChatService routedChat,
    IChatCacheService cache,
    IOptions<ModelRoutingOptions> options,
    ILogger<Program> logger) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    [ProducesResponseType<ChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ChatResponse>> Chat([FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt)) return BadRequest(new ApiError("Prompt is required."));
        return Ok(await chatService.ChatAsync(request.Prompt, cancellationToken));
    }

    [HttpPost("routed")]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    [ProducesResponseType<RoutedChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<RoutedChatResponse>> Routed([FromBody] RoutedChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Message)) return BadRequest(new ApiError("Message is required."));
        if (request.RequiresTools || request.RequiresImages || request.RequiresStreaming)
            return BadRequest(new ApiError("This endpoint currently supports text-only chat. " +
                "Use routing preview to test other capabilities."));
        try { return Ok(await routedChat.ChatAsync(request, cancellationToken)); }
        catch (NoEligibleModelException ex) { return UnprocessableEntity(new ApiError(ex.Message)); }
    }

    [HttpPost("cached")]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    [ProducesResponseType<CachedChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<CachedChatResponse>> Cached([FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt)) return BadRequest(new ApiError("Prompt is required."));
        if (request.Prompt.Length > 4000) return BadRequest(new ApiError("Prompt exceeds 4000 characters."));
        try
        {
            var result = await cache.ChatAsync(request.Prompt, cancellationToken);
            return Ok(new CachedChatResponse(result.Response, result.Cached));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning("Cached chat request failed. Type: {ExceptionType}", ex.GetType().Name);
            return Problem(detail: "A complete response could not be generated.", statusCode: StatusCodes.Status502BadGateway);
        }
    }

    [HttpPost("stream")]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ChatStreamEvent), StatusCodes.Status200OK, "text/event-stream",
        Description = "Incremental SSE frames: delta, stop, usage, completed or error. Data contains ChatStreamEvent JSON; interruptions emit an error object.")]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status502BadGateway)]
    public async Task Stream([FromBody] ChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            await Response.WriteAsJsonAsync(new ApiError("Prompt is required."), cancellationToken);
            return;
        }
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";
        try
        {
            await foreach (var item in chatService.StreamChatAsync(request.Prompt, cancellationToken))
            {
                var json = JsonSerializer.Serialize(item, JsonSerializerOptions.Web);
                await Response.WriteAsync($"event: {item.EventType}\n" + $"data: {json}\n\n", cancellationToken);
                await Response.Body.FlushAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Streaming request cancelled by client.");
        }
        catch (AiCapacityExceededException) when (!Response.HasStarted) { throw; }
        catch (Exception ex)
        {
            logger.LogError("Streaming request failed. Type: {ExceptionType}", ex.GetType().Name);
            if (cancellationToken.IsCancellationRequested) return;
            if (!Response.HasStarted)
            {
                Response.StatusCode = StatusCodes.Status502BadGateway;
                await Response.WriteAsJsonAsync(new ApiError("Bedrock streaming failed."), cancellationToken);
                return;
            }
            await Response.WriteAsync("event: error\n" + "data: {\"error\":\"Streaming interrupted.\"}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }
    }
    [DevelopmentOnly]
    [HttpPost("/api/ai/routing/simulate-fallback")]
    [DisableRateLimiting]
    [ProducesResponseType<RoutedChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<RoutedChatResponse>> SimulateFallback([FromBody] RoutedChatRequest request, CancellationToken cancellationToken)
    {
        if (!options.Value.SimulationMode) return BadRequest(new ApiError("Simulation mode must be enabled."));
        if (string.IsNullOrWhiteSpace(request.Message)) return BadRequest(new ApiError("Message is required."));
        try { return Ok(await routedChat.ChatAsync(request, cancellationToken, simulatePrimaryFailure: true)); }
        catch (NoEligibleModelException ex) { return UnprocessableEntity(new ApiError(ex.Message)); }
    }
}
