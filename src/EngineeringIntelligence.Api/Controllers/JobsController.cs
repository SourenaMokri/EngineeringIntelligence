using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/ai/jobs")]
[Tags("AI Jobs")]
public sealed class JobsController(AiJobService jobs, IAiJobStore store) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting("ai-api")]
    [ProducesResponseType<JobSubmissionResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests, Description = "Request rate limit or job queue rejection.")]
    public ActionResult<JobSubmissionResponse> Submit([FromBody] RoutedChatRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Message)) return BadRequest(new ApiError("Message is required."));
        if (request.RequiresStreaming) return BadRequest(new ApiError("Background jobs return a complete response."));
        var job = jobs.Submit(request);
        if (job is null)
        {
            Response.Headers["Retry-After"] = "5";
            return StatusCode(StatusCodes.Status429TooManyRequests, new JobQueueRejection("AI job queue is full.", 5));
        }
        var statusUrl = $"/api/ai/jobs/{job.JobId}";
        return Accepted(statusUrl, new JobSubmissionResponse(job.JobId, job.GetSnapshot().Status,
            job.CreatedAt, statusUrl, $"{statusUrl}/result"));
    }

    [HttpGet("{jobId:guid}")]
    [ProducesResponseType<AiJobSnapshot>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public ActionResult<AiJobSnapshot> Get([FromRoute] Guid jobId)
    {
        var job = store.Get(jobId);
        return job is null ? NotFound(new ApiError("Job not found or expired.")) : Ok(job.GetSnapshot());
    }

    [HttpGet("{jobId:guid}/result")]
    [ProducesResponseType<JobResultResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<AiJobSnapshot>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<JobErrorResponse>(StatusCodes.Status409Conflict)]
    public IActionResult Result([FromRoute] Guid jobId)
    {
        var job = store.Get(jobId);
        if (job is null) return NotFound(new ApiError("Job not found or expired."));
        var snapshot = job.GetSnapshot();
        return snapshot.Status switch
        {
            nameof(AiJobStatus.Completed) => Ok(new JobResultResponse(jobId, snapshot.Status, snapshot.DurationMs, job.GetResult())),
            nameof(AiJobStatus.Failed) => Conflict(new JobErrorResponse(jobId, snapshot.Status, snapshot.Error)),
            nameof(AiJobStatus.Cancelled) => Conflict(new JobErrorResponse(jobId, snapshot.Status, "Job was cancelled.")),
            _ => Accepted($"/api/ai/jobs/{jobId}", snapshot)
        };
    }

    [HttpDelete("{jobId:guid}")]
    [ProducesResponseType<AiJobSnapshot>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<JobCancellationError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AiJobSnapshot>> Cancel([FromRoute] Guid jobId)
    {
        var job = store.Get(jobId);
        if (job is null) return NotFound(new ApiError("Job not found or expired."));
        if (!await job.CancelAsync()) return Conflict(new JobCancellationError("Job is already in a terminal state.", job.GetSnapshot().Status));
        return Ok(job.GetSnapshot());
    }
}
