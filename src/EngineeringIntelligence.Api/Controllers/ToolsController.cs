using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/ai/chat/tools")]
[Tags("AI")]
public sealed class ToolsController(IChatService chatService) : ControllerBase
{
    [HttpPost(Name = "ChatWithTools")]
    [EnableRateLimiting("ai-api")]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    [ProducesResponseType<ToolChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<ToolChatResponse>> Chat([FromBody] ToolChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Message)) return BadRequest(new ApiError("Message is required."));
        if (request.Message.Length > 4000) return BadRequest(new ApiError("Message cannot exceed 4000 characters."));
        try { return Ok(await chatService.ChatWithToolsAsync(request.Message, cancellationToken)); }
        catch (InvalidOperationException)
        {
            return Problem(title: "AI processing failed", detail: "The tool interaction could not be completed.",
                statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
