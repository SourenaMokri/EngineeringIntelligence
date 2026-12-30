using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/semantic-search")]
[EnableRateLimiting("ai-api")]
public sealed class SemanticSearchController(ISemanticSearchService service, IOptions<VectorSearchOptions> searchOptions,
    IOptions<EmbeddingVersioningOptions>? versioning = null) : ControllerBase
{
    [HttpPost("documents")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(string), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> IndexDocument([FromBody] IndexDocumentRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Content))
            return BadRequest("Id, title and content are required.");

        await service.IndexAsync(request, cancellationToken);
        if (versioning?.Value.Enabled == true)
            return Accepted(new { request.Id, request.Title, Indexed = false, Status = "Queued", ActiveVersionUrl = "/api/embedding-versions/active" });
        return Ok(new { request.Id, request.Title, Indexed = true });
    }

    [HttpPost("search")]
    [ProducesResponseType<SemanticSearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(string), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SemanticSearchResponse>> Search([FromBody] SemanticSearchRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
            return BadRequest("Query is required.");
        if (request.TopK < 1 || request.TopK > searchOptions.Value.MaxTopK)
            return BadRequest($"TopK must be between 1 and {searchOptions.Value.MaxTopK}.");
        if (request.MinimumScore is < -1 or > 1)
            return BadRequest("MinimumScore must be between -1 and 1.");

        return Ok(await service.SearchAsync(request, cancellationToken));
    }
}
