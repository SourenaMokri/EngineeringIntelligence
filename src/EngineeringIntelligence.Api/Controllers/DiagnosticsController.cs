using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[DevelopmentOnly]
[Route("api")]
public sealed class DiagnosticsController(AiConcurrencyLimiter limiter, AiFailureSimulator simulator,
    StructuredOutputParser parser) : ControllerBase
{
    [HttpGet("ai/limits/status")]
    public ActionResult<CapacityStatusResponse> Capacity()
    {
        var statistics = limiter.GetStatistics();
        return Ok(new CapacityStatusResponse(statistics?.CurrentAvailablePermits, statistics?.CurrentQueuedCount,
            statistics?.TotalSuccessfulLeases, statistics?.TotalFailedLeases));
    }

    [HttpPost("ai/limits/concurrency-test")]
    public async Task<ActionResult<MessageResponse>> ConcurrencyTest(CancellationToken cancellationToken)
    {
        using var lease = await limiter.AcquireAsync(cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(8), cancellationToken);
        return Ok(new MessageResponse("AI invocation completed"));
    }

    [HttpPost("ai/limits/test")]
    [EnableRateLimiting("ai-api")]
    public ActionResult<MessageResponse> RateLimitTest() => Ok(new MessageResponse("Request accepted"));

    [HttpPost("ai/resilience/simulate/{scenario}")]
    public async Task<ActionResult<AiSimulationResult>> Simulate([FromRoute] string scenario, CancellationToken cancellationToken)
        => Ok(await simulator.RunAsync(scenario.ToLowerInvariant(), cancellationToken));

    [HttpGet("debug/meeting-schema")]
    [ProducesResponseType(typeof(System.Text.Json.JsonElement), StatusCodes.Status200OK, "application/schema+json")]
    public IActionResult MeetingSchema() => Content(parser.GenerateSchema<StructuredMeetingSummary>(), "application/schema+json");
}
