using EngineeringIntelligence.Application;
using EngineeringIntelligence.AI.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/search")]
[EnableRateLimiting("ai-api")]
public sealed class SearchController(IKeywordSearchService service, IHybridSearchService hybridService,
    RerankingService rerankingService) : ControllerBase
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

    [HttpPost("rerank")]
    [ProducesResponseType<RerankingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<RerankingResponse>> Rerank(
        [FromBody] RerankSearchRequest request, CancellationToken cancellationToken)
    {
        if (request.TopK > request.CandidateCount)
            return BadRequest("TopK cannot exceed CandidateCount.");
        if (string.IsNullOrWhiteSpace(request.Query))
            return BadRequest("Query is required.");

        var hybridResults = await hybridService.SearchAsync(
            new HybridSearchRequest(request.Query, request.CandidateCount), cancellationToken);
        var candidates = hybridResults.Results.Select((result, index) => new RerankCandidate(
            result.ChunkId, result.Content, result.FusionScore, index + 1)).ToList();
        return Ok(await rerankingService.RerankAsync(request.Query, candidates,
            request.Reranker, request.TopK, cancellationToken));
    }
}
