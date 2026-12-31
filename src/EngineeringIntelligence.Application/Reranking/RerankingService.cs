using System.Diagnostics;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.DependencyInjection;

namespace EngineeringIntelligence.Application;

public sealed class RerankingService(
    [FromKeyedServices(RerankerType.Keyword)] IReranker keyword,
    [FromKeyedServices(RerankerType.Bedrock)] IReranker bedrock,
    ILogger<RerankingService> logger)
{
    public async Task<RerankingResponse> RerankAsync(
        string query,
        IReadOnlyList<RerankCandidate> candidates,
        RerankerType type,
        int topK,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(topK);
        cancellationToken.ThrowIfCancellationRequested();
        var selected = type switch
        {
            RerankerType.Keyword => keyword,
            RerankerType.Bedrock => bedrock,
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
        using var activity = RetrievalTelemetry.ActivitySource.StartActivity("retrieval.rerank");
        activity?.SetTag("reranker.requested", type.ToString());
        activity?.SetTag("candidate.count", candidates.Count);
        activity?.SetTag("top_k", topK);
        RetrievalTelemetry.RerankRequests.Add(1,
            new KeyValuePair<string, object?>("reranker", type.ToString()));
        var timer = Stopwatch.StartNew();
        var applied = type;
        var fallbackUsed = false;
        IReadOnlyList<RerankedResult> results;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            results = await selected.RerankAsync(query, candidates, timeout.Token);
        }
        catch (Exception ex) when (
            type == RerankerType.Bedrock && !cancellationToken.IsCancellationRequested &&
            ex is InvalidDataException or JsonException or TimeoutException
                or OperationCanceledException or HttpRequestException)
        {
            logger.LogWarning("Bedrock reranking failed. ErrorType: {ErrorType}. Using keyword fallback.", ex.GetType().Name);
            fallbackUsed = true;
            applied = RerankerType.Keyword;
            results = await keyword.RerankAsync(query, candidates, cancellationToken);
        }
        timer.Stop();
        activity?.SetTag("reranker.applied", applied.ToString());
        activity?.SetTag("fallback.used", fallbackUsed);
        RetrievalTelemetry.RerankDuration.Record(timer.Elapsed.TotalMilliseconds,
            new KeyValuePair<string, object?>("reranker", type.ToString()));
        if (fallbackUsed)
            RetrievalTelemetry.RerankFallbacks.Add(1);
        logger.LogInformation(
            "Reranking completed. Reranker={Reranker}, Candidates={CandidateCount}, DurationMs={DurationMs}, Fallback={FallbackUsed}",
            applied, candidates.Count, timer.ElapsedMilliseconds, fallbackUsed);
        return new RerankingResponse(type.ToString(), applied.ToString(), fallbackUsed,
            candidates.Count, timer.ElapsedMilliseconds, results.Take(topK).ToList());
    }
}
