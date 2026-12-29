using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("v1/embeddings")]
[Route("api/embeddings")]
public sealed class EmbeddingsController(
    IEmbeddingService embeddingService,
    IEmbeddingComparisonService embeddingComparisonService) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting("ai-api")]
    [ProducesResponseType<EmbeddingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<EmbeddingResponse>> Generate([FromBody] EmbeddingRequest request, CancellationToken cancellationToken)
    {
        var result = await embeddingService.EmbedAsync(request.Text, cancellationToken);
        return Ok(new EmbeddingResponse(result.ModelId, result.Dimensions, result.InputTokens, result.DurationMs, result.Embedding));
    }

    [HttpPost("compare")]
    [EnableRateLimiting("ai-api")]
    [ProducesResponseType<CompareEmbeddingsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<CompareEmbeddingsResponse>> Compare(
        [FromBody] CompareEmbeddingsRequest request, CancellationToken cancellationToken)
    {
        var response = await embeddingComparisonService.CompareAsync(request.Text1, request.Text2, cancellationToken);
        return Ok(response);
    }
}
