using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/search")]
[EnableRateLimiting("ai-api")]
public sealed class SearchController(IKeywordSearchService service, IHybridSearchService hybridService) : ControllerBase
{
    [HttpPost("keyword")]
    [ProducesResponseType<KeywordSearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<KeywordSearchResponse>> Search([FromBody] KeywordSearchRequest request, CancellationToken cancellationToken)
        => Ok(await service.SearchAsync(request, cancellationToken));

    [HttpPost("hybrid")]
    [ProducesResponseType<HybridSearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<HybridSearchResponse>> HybridSearch([FromBody] HybridSearchRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query)) return BadRequest("Query is required.");
        return Ok(await hybridService.SearchAsync(request, cancellationToken));
    }
}
