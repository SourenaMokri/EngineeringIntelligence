using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Controllers;

[ApiController]
[Route("api/embedding-versions")]
[DevelopmentOnly]
[EnableRateLimiting("ai-api")]
[RequestSizeLimit(65536)]
public sealed class EmbeddingVersionsController(IEmbeddingIndexStore store, ITenantContext tenant,
    IOptions<EmbeddingVersioningOptions> options, ILogger<EmbeddingVersionsController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<EmbeddingVersion>>(200)]
    public Task<IActionResult> List(CancellationToken token) => Execute(async () => Ok(await store.ListAsync(token)));

    [HttpGet("active")]
    [ProducesResponseType<EmbeddingVersion>(200)]
    public Task<IActionResult> Active(CancellationToken token) => Execute(async () =>
        Ok(await store.GetActiveAsync(token) ?? throw new KeyNotFoundException("No active embedding version exists.")));

    [HttpPost]
    [ProducesResponseType<EmbeddingVersion>(201)]
    [ProducesResponseType<ProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(409)]
    public Task<IActionResult> Create([FromBody] CreateEmbeddingVersionRequest request, CancellationToken token) => Execute(async () =>
    {
        var version = await store.CreateAsync(request, token);
        return Created("/api/embedding-versions", version);
    });

    [HttpPost("{version}/reindex")]
    [ProducesResponseType<ReindexProgress>(202)]
    public Task<IActionResult> Reindex(string version, [FromBody] ReindexRequest request, CancellationToken token) => Execute(async () =>
        Accepted($"/api/embedding-versions/{Uri.EscapeDataString(version)}/progress",
            await store.QueueAsync(version, tenant.TenantId, request, token)));

    [HttpGet("{version}/progress")]
    [ProducesResponseType<ReindexProgress>(200)]
    public Task<IActionResult> Progress(string version, CancellationToken token) => Execute(async () =>
        Ok(await store.ProgressAsync(version, tenant.TenantId, token) ?? throw new KeyNotFoundException("No re-index job exists.")));

    [HttpPost("{version}/activate")]
    public Task<IActionResult> Activate(string version, CancellationToken token) => Switch(version, false, token);

    [HttpPost("{version}/rollback")]
    public Task<IActionResult> Rollback(string version, CancellationToken token) => Switch(version, true, token);

    private Task<IActionResult> Switch(string version, bool rollback, CancellationToken token) => Execute(async () =>
    {
        using var activity = AiTelemetry.ActivitySource.StartActivity("embedding.version.switch");
        activity?.SetTag("embedding.version", version);
        activity?.SetTag("embedding.rollback", rollback);
        await store.SwitchAsync(version, tenant.TenantId, rollback, options.Value.RequiredStrategies, token);
        EmbeddingVersionTelemetry.Switches.Add(1, new KeyValuePair<string, object?>("rollback", rollback));
        logger.LogInformation("Embedding version switched. Version: {Version}, Rollback: {Rollback}", version, rollback);
        return Ok(await store.GetByVersionAsync(version, token));
    });

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        if (!options.Value.Enabled) return Problem(statusCode: 503, title: "Embedding versioning is disabled",
            detail: "Apply Module 3.11 migrations and enable EmbeddingVersioning.");
        try { return await action(); }
        catch (ArgumentException ex) { return Problem(statusCode: 400, title: "Invalid embedding version request", detail: ex.Message); }
        catch (KeyNotFoundException ex) { return Problem(statusCode: 404, title: "Embedding version not found", detail: ex.Message); }
        catch (EmbeddingVersionConflictException ex) { return Problem(statusCode: 409, title: "Embedding version conflict", detail: ex.Message); }
    }
}
