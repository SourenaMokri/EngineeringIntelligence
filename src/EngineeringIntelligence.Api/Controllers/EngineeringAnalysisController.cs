using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/engineering/analyse")]
public sealed class EngineeringAnalysisController(IEngineeringAnalysisWorkflow workflow) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    [EnableRateLimiting("ai-api")]
    [ProducesResponseType<EngineeringAnalysisResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<EngineeringAnalysisResponse>> Analyse(
        [FromBody] EngineeringAnalysisRequest request, CancellationToken cancellationToken)
    {
        var errors = EngineeringAnalysisValidator.Validate(request);
        if (errors.Count > 0)
        {
            foreach (var (field, messages) in errors)
                foreach (var message in messages)
                    ModelState.AddModelError(field, message);
            return ValidationProblem(ModelState);
        }
        return Ok(await workflow.ExecuteAsync(request, cancellationToken));
    }
}
