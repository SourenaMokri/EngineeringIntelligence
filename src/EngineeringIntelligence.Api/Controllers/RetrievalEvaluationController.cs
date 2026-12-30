using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/evaluation/retrieval")]
[DevelopmentOnly]
[EnableRateLimiting("ai-api")]
[RequestSizeLimit(1_048_576)]
public sealed class RetrievalEvaluationController(RetrievalEvaluationService evaluationService,
    IEvaluationDatasetStore datasets, IOptions<RetrievalEvaluationOptions> options,
    EmbeddingVersionComparisonService? versionComparison = null) : ControllerBase
{
    [HttpPost("compare-versions")]
    public async Task<ActionResult<VersionComparisonResult>> CompareVersions([FromBody] VersionComparisonRequest request, CancellationToken token)
    {
        try { return Ok(await versionComparison!.CompareAsync(request, token)); }
        catch (ArgumentException ex) { return Problem(statusCode: 400, title: "Invalid version comparison", detail: ex.Message); }
        catch (KeyNotFoundException ex) { return Problem(statusCode: 404, title: "Version or dataset not found", detail: ex.Message); }
        catch (EmbeddingVersionConflictException ex) { return Problem(statusCode: 409, title: "Version comparison conflict", detail: ex.Message); }
    }

    [HttpPost("benchmark-dataset")]
    [ProducesResponseType<IReadOnlyList<EvaluationReport>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<EvaluationReport>>> BenchmarkDataset(
        [FromBody] DatasetBenchmarkRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await evaluationService.BenchmarkDatasetAsync(request, datasets, cancellationToken));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("benchmark")]
    [ProducesResponseType<IReadOnlyList<EvaluationReport>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<EvaluationReport>>> Benchmark(
        [FromBody] BenchmarkRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await evaluationService.BenchmarkAsync(request, cancellationToken));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("run")]
    [ProducesResponseType<EvaluationReport>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<EvaluationReport>> Run(
        [FromBody] EvaluationRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await evaluationService.EvaluateAsync(request, cancellationToken));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("metrics")]
    [ProducesResponseType<RetrievalMetrics>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<RetrievalMetrics> CalculateMetrics([FromBody] CalculateMetricsRequest request)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(request);
            EvaluationValidation.ValidateTopK(request.TopK, options.Value);
            if (request.RetrievedDocumentIds is null || request.RelevantDocuments is null
                || request.RetrievedDocumentIds.Count > options.Value.MaxRelevantDocuments
                || request.RelevantDocuments.Count > options.Value.MaxRelevantDocuments)
                throw new ArgumentException("Invalid document count.");
            var metrics = RetrievalMetricsCalculator.Calculate(
                request.RetrievedDocumentIds, request.RelevantDocuments, request.TopK);
            return Ok(metrics);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}
