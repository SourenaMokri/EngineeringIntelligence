using System.Text.Json;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/meetings")]
[Tags("Meetings")]
[EnableRateLimiting("ai-api")]
[ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
public sealed class MeetingsController(IMeetingSummaryService summaries, StructuredMeetingService structured) : ControllerBase
{
    [HttpPost("summarise", Name = "SummariseMeeting")]
    [ProducesResponseType<MeetingSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<MeetingSummaryResponse>> Summarise([FromBody] MeetingSummaryRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Transcript)) return BadRequest(new ApiError("Meeting transcript is required."));
        if (request.Transcript.Length > 20_000) return BadRequest(new ApiError("Transcript exceeds 20,000 characters."));
        if (request.PromptVersion is not ("v1" or "v2")) return BadRequest(new ApiError("Supported versions are v1 and v2."));
        return Ok(await summaries.SummariseAsync(request, cancellationToken));
    }

    [HttpPost("summarise/structured", Name = "SummariseMeetingStructured")]
    [ProducesResponseType<StructuredMeetingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<StructuredMeetingResponse>> Structured([FromBody] StructuredMeetingRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Transcript)) return BadRequest(new ApiError("Transcript is required."));
        try { return Ok(await structured.SummariseAsync(request.Transcript, cancellationToken)); }
        catch (JsonException)
        {
            return Problem(title: "Invalid model output", detail: "The model returned an invalid JSON contract.", statusCode: StatusCodes.Status502BadGateway);
        }
        catch (InvalidDataException)
        {
            return Problem(title: "Output validation failed", detail: "The generated summary failed validation.", statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
