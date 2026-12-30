using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class HybridSearchService(ISemanticRetriever semantic, IKeywordRetriever keyword, IRankFusionService fusion,
    IOptions<HybridSearchOptions> options, ILogger<HybridSearchService> logger,
    EmbeddingRetrievalContext? versionContext = null) : IHybridSearchService
{
    private readonly HybridSearchOptions _options = options.Value;

    public async Task<HybridSearchResponse> SearchAsync(HybridSearchRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.Query)) throw new HybridSearchValidationException("Query is required.");
        if (request.Query.Length > 2000) throw new HybridSearchValidationException("Query must not exceed 2000 characters.");
        if (request.TopK is < 1 or > 20) throw new HybridSearchValidationException("TopK must be between 1 and 20.");
        MetadataJson.ValidateFilters(request.Filters);
        using var versionPin = versionContext?.Enabled == true
            ? versionContext.Pin(await versionContext.ResolveAsync(cancellationToken)) : null;
        var totalTimer = Stopwatch.StartNew();
        using var activity = AiTelemetry.ActivitySource.StartActivity("search.hybrid");
        var candidateK = Math.Min(request.TopK * _options.CandidateMultiplier, _options.MaxCandidates);
        activity?.SetTag("search.top_k", request.TopK);
        activity?.SetTag("search.candidate_k", candidateK);
        activity?.SetTag("search.filters.count", request.Filters?.CountActiveFilters() ?? 0);
        var status = "success";
        try
        {
            var semanticTask = ExecuteAsync("semantic", ct => semantic.RetrieveAsync(request.Query, candidateK, request.Filters, ct), cancellationToken);
            var keywordTask = ExecuteAsync("keyword", ct => keyword.RetrieveAsync(request.Query, candidateK, request.Filters, ct), cancellationToken);
            await Task.WhenAll(semanticTask, keywordTask);
            cancellationToken.ThrowIfCancellationRequested();
            var semanticResult = await semanticTask;
            var keywordResult = await keywordTask;
            var failures = new[] { semanticResult, keywordResult }.Where(result => result.Failed).Select(result => result.Name).ToArray();
            if (failures.Length == 2 || failures.Length > 0 && !_options.EnablePartialResults)
            {
                activity?.SetStatus(ActivityStatusCode.Error);
                throw new RetrievalUnavailableException("Search retrieval is unavailable.");
            }
            var fusionTimer = Stopwatch.StartNew();
            IReadOnlyList<HybridSearchResult> results;
            using (var fusionActivity = AiTelemetry.ActivitySource.StartActivity("search.hybrid.fusion"))
            {
                results = fusion.Fuse(semanticResult.Results, keywordResult.Results, request.TopK, request.IncludeDiagnostics);
                fusionActivity?.SetTag("search.results.count", results.Count);
            }
            fusionTimer.Stop();
            var semanticIds = semanticResult.Results.Select(result => result.ChunkId).ToHashSet(StringComparer.Ordinal);
            var keywordIds = keywordResult.Results.Select(result => result.ChunkId).ToHashSet(StringComparer.Ordinal);
            var overlapCount = semanticIds.Intersect(keywordIds, StringComparer.Ordinal).Count();
            var uniqueCount = semanticIds.Union(keywordIds, StringComparer.Ordinal).Count();
            totalTimer.Stop();
            activity?.SetTag("search.results.count", results.Count);
            activity?.SetTag("search.partial", failures.Length > 0);
            logger.LogInformation("Hybrid search completed. SemanticCount: {SemanticCount}, KeywordCount: {KeywordCount}, OverlapCount: {OverlapCount}, ReturnedCount: {ReturnedCount}, Partial: {Partial}, DurationMs: {DurationMs}",
                semanticResult.Results.Count, keywordResult.Results.Count, overlapCount, results.Count, failures.Length > 0, totalTimer.ElapsedMilliseconds);
            HybridSearchTelemetry.Candidates.Record(semanticResult.Results.Count, new KeyValuePair<string, object?>("retriever", "semantic"));
            HybridSearchTelemetry.Candidates.Record(keywordResult.Results.Count, new KeyValuePair<string, object?>("retriever", "keyword"));
            HybridSearchTelemetry.Overlap.Record(overlapCount);
            if (failures.Length > 0)
            {
                status = "partial";
                HybridSearchTelemetry.PartialResponses.Add(1);
            }
            activity?.SetStatus(ActivityStatusCode.Ok);
            var diagnostics = request.IncludeDiagnostics ? new HybridSearchDiagnostics(candidateK, semanticResult.Results.Count,
                keywordResult.Results.Count, uniqueCount, overlapCount, semanticResult.DurationMs, keywordResult.DurationMs,
                fusionTimer.ElapsedMilliseconds, totalTimer.ElapsedMilliseconds) : null;
            return new HybridSearchResponse(results, failures.Length > 0, failures, diagnostics);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = "cancelled";
            throw;
        }
        catch (Exception exception)
        {
            status = "error";
            activity?.SetStatus(ActivityStatusCode.Error);
            activity?.SetTag("error.type", exception.GetType().Name);
            throw;
        }
        finally
        {
            activity?.SetTag("search.status", status);
            HybridSearchTelemetry.Duration.Record(totalTimer.Elapsed.TotalSeconds, new KeyValuePair<string, object?>("status", status));
        }
    }

    private async Task<RetrievalOutcome> ExecuteAsync(string name, Func<CancellationToken, Task<IReadOnlyList<SearchCandidate>>> retrieve, CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        using var activity = AiTelemetry.ActivitySource.StartActivity("search.hybrid." + name);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.BranchTimeoutSeconds));
        try
        {
            var results = await retrieve(timeout.Token);
            cancellationToken.ThrowIfCancellationRequested();
            timeout.Token.ThrowIfCancellationRequested();
            activity?.SetTag("search.results.count", results.Count);
            return new RetrievalOutcome(name, results, timer.ElapsedMilliseconds, false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            HybridSearchTelemetry.RetrievalFailures.Add(1, new KeyValuePair<string, object?>("retriever", name), new KeyValuePair<string, object?>("reason", "timeout"));
            logger.LogWarning("{Retriever} retrieval timed out", name);
        }
        catch (RetrievalUnavailableException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            HybridSearchTelemetry.RetrievalFailures.Add(1, new KeyValuePair<string, object?>("retriever", name), new KeyValuePair<string, object?>("reason", "unavailable"));
            logger.LogWarning("{Retriever} retrieval unavailable. ErrorType: {ErrorType}", name, exception.InnerException?.GetType().Name ?? exception.GetType().Name);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            activity?.SetTag("search.status", "cancelled");
            throw;
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            activity?.SetTag("error.type", exception.GetType().Name);
            throw;
        }
        cancellationToken.ThrowIfCancellationRequested();
        activity?.SetStatus(ActivityStatusCode.Error);
        return new RetrievalOutcome(name, [], timer.ElapsedMilliseconds, true);
    }
}

internal sealed record RetrievalOutcome(string Name, IReadOnlyList<SearchCandidate> Results, long DurationMs, bool Failed);
