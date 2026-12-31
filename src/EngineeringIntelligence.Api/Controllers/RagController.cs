using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/rag")]
[EnableRateLimiting("ai-api")]
public sealed class RagController(IRagOrchestrator orchestrator, IOptions<RagOptions> options) : ControllerBase
{
    private readonly RagOptions _options = options.Value;

    [HttpPost("ask")]
    [ProducesResponseType(typeof(RagResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<RagResponse>> Ask(
        [FromBody] RagRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Question))
            ModelState.AddModelError(nameof(request.Question), "Question is required.");
        else if (request.Question.Length > _options.MaxQuestionLength)
            ModelState.AddModelError(nameof(request.Question), $"Question cannot exceed {_options.MaxQuestionLength} characters.");

        if (request.TopK < 1 || request.TopK > _options.MaxTopK)
            ModelState.AddModelError(nameof(request.TopK), $"TopK must be between 1 and {_options.MaxTopK}.");

        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return Ok(await orchestrator.AskAsync(request, cancellationToken));
    }
}
