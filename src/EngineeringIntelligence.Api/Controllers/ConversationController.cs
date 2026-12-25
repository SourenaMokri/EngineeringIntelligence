using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/ai/conversations")]
public sealed class ConversationController(IConversationService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<CreateConversationResponse>(StatusCodes.Status201Created)]
    public ActionResult<CreateConversationResponse> Create()
    {
        var conversation = service.Create();
        return Created($"/api/ai/conversations/{conversation.ConversationId}", conversation);
    }

    [HttpPost("{conversationId:guid}/messages")]
    [EnableRateLimiting("ai-api")]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    [ProducesResponseType<ConversationChatResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationChatResponse>> SendMessage([FromRoute] Guid conversationId,
        [FromBody] ConversationChatRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Message)) return BadRequest(new ApiError("Message is required."));
        if (request.Message.Length > 10000) return BadRequest(new ApiError("Message exceeds 10,000 characters."));
        var response = await service.SendMessageAsync(conversationId, request.Message, cancellationToken);
        return response is null ? NotFound(new ApiError("Conversation not found or expired.")) : Ok(response);
    }

    [HttpGet("{conversationId:guid}")]
    [ProducesResponseType<ConversationHistoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationHistoryResponse>> History([FromRoute] Guid conversationId, CancellationToken cancellationToken)
    {
        var history = await service.GetHistoryAsync(conversationId, cancellationToken);
        return history is null ? NotFound(new ApiError("Conversation not found or expired.")) : Ok(history);
    }

    [HttpDelete("{conversationId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public IActionResult Delete([FromRoute] Guid conversationId)
    {
        service.Delete(conversationId);
        return NoContent();
    }
}
