using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/search/keyword")]
[EnableRateLimiting("ai-api")]
public sealed class KeywordSearchController(IKeywordSearchService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<KeywordSearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<KeywordSearchResponse>> Search([FromBody] KeywordSearchRequest request, CancellationToken cancellationToken)
        => Ok(await service.SearchAsync(request, cancellationToken));
}
