using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SemanticCacheAskRequest([Required, StringLength(50000, MinimumLength = 1)] string Question);

[ApiController]
[Route("api/semantic-cache")]
[DevelopmentOnly]
[EnableRateLimiting("ai-api")]
[RequestSizeLimit(65536)]
public sealed class SemanticCacheController(ISemanticCacheService cache, ISemanticCacheRepository repository,
    ICacheIdentityContext identity, ICacheKeyGenerator keys, SemanticCacheEvaluationService evaluation,
    CacheInfrastructureGuard guard, IOptions<SemanticCacheOptions> options) : ControllerBase
{
    private string Owner => keys.OwnerHash(new(identity.Identity, "", "", "", new(Guid.Empty, "", "", 0, false)));
    [HttpPost("ask")]
    [ProducesResponseType<SemanticCacheResponse>(200)]
    [ProducesResponseType(400)]
    public async Task<IActionResult> Ask(SemanticCacheAskRequest request, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > options.Value.MaxQuestionLength)
            return BadRequest(new { error = "Question is required and must fit MaxQuestionLength." });
        return Ok(await cache.AskAsync(request.Question, token));
    }
    [HttpGet("stats")]
    [ProducesResponseType<SemanticCacheStats>(200)]
    public Task<IActionResult> Stats(CancellationToken token) => Management(ct => repository.StatsAsync(Owner, ct), token);
    [HttpGet("entries")]
    [ProducesResponseType<CacheEntryPage>(200)]
    public Task<IActionResult> Entries([FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20, CancellationToken token = default) =>
        Management(ct => repository.ListAsync(Owner, page, pageSize, ct), token);
    [HttpDelete("entries/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken token)
    {
        var result = await guard.RunAsync("invalidate", ct => repository.DeleteAsync(Owner, id, ct), token);
        return !result.Success ? Problem(statusCode: 503, title: "Cache invalidation unavailable")
            : result.Value ? NoContent() : NotFound();
    }
    [HttpDelete("entries")]
    public async Task<IActionResult> Clear(CancellationToken token)
    {
        var result = await guard.RunAsync("invalidate", ct => repository.DeleteAsync(Owner, null, ct), token);
        return result.Success ? NoContent() : Problem(statusCode: 503, title: "Cache invalidation unavailable");
    }
    [HttpPost("evaluate")]
    [ProducesResponseType<SemanticCacheEvaluationReport>(200)]
    public async Task<IActionResult> Evaluate(CancellationToken token)
    {
        if (!options.Value.Enabled) return Problem(statusCode: 503, title: "Enable semantic caching before evaluation");
        try { return Ok(await evaluation.EvaluateAsync(token)); }
        catch (InvalidOperationException) { return Problem(statusCode: 409, title: "An active embedding version and configured pricing are required"); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Problem(statusCode: 504, title: "Cache evaluation timed out"); }
    }
    private async Task<IActionResult> Management<T>(Func<CancellationToken, Task<T>> operation, CancellationToken token)
    {
        var result = await guard.RunAsync("management", operation, token);
        return result.Success ? Ok(result.Value) : Problem(statusCode: 503, title: "Cache store unavailable");
    }
}
