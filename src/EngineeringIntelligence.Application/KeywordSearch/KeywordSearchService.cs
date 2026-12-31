using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class KeywordSearchService(IKeywordSearchStore retriever, IOptions<KeywordSearchOptions> options,
    ILogger<KeywordSearchService> logger, EmbeddingRetrievalContext? versionContext = null,
    IVersionedEmbeddingRepository? versionedRepository = null) : IKeywordSearchService
{
    public Task<KeywordSearchResponse> SearchAsync(KeywordSearchRequest request, CancellationToken cancellationToken)
        => SearchCoreAsync(request, cancellationToken, false);

    public async Task<IReadOnlyList<SearchCandidate>> RetrieveCandidatesAsync(string query, int candidateK, MetadataFilter? filters, CancellationToken cancellationToken)
    {
        CandidateRetrievalLimits.Validate(candidateK);
        return (await SearchCoreAsync(new KeywordSearchRequest(query, candidateK, filters), cancellationToken, true)).Results
            .Select(result => new SearchCandidate(result.ChunkId, result.DocumentId, result.Content, result.LexicalScore)
            { Title = result.Title, Metadata = result.Metadata }).ToArray();
    }

    private async Task<KeywordSearchResponse> SearchCoreAsync(KeywordSearchRequest request, CancellationToken cancellationToken, bool candidateRetrieval)
    {
        var started = Stopwatch.GetTimestamp();
        using var activity = AiTelemetry.ActivitySource.StartActivity("ai.keyword.search");
        activity?.SetTag("search.type", "keyword");
        var status = "success";
        var matchType = "full_text";
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var settings = options.Value;
            if (string.IsNullOrWhiteSpace(request.Query)) throw new KeywordSearchValidationException("Query is required.");
            if (request.Query.Length > settings.MaxQueryLength) throw new KeywordSearchValidationException($"Query must not exceed {settings.MaxQueryLength} characters.");
            var topK = request.TopK ?? settings.DefaultTopK;
            var maximum = candidateRetrieval ? CandidateRetrievalLimits.Maximum : settings.MaxTopK;
            if (topK < 1 || topK > maximum) throw new KeywordSearchValidationException($"TopK must be between 1 and {maximum}.");
            MetadataJson.ValidateFilters(request.Filters);
            var code = DocumentIdentifiers.ExactCode(request.Query);
            matchType = code is null ? "full_text" : "exact_identifier";
            activity?.SetTag("search.match_type", matchType);
            activity?.SetTag("search.top_k", topK);
            activity?.SetTag("search.filters.count", request.Filters?.CountActiveFilters() ?? 0);
            var retrievalRequest = new KeywordRetrievalRequest(request.Query, topK, request.Filters, code, candidateRetrieval);
            var hits = versionContext?.Enabled == true
                ? await versionedRepository!.KeywordAsync(await versionContext.ResolveAsync(cancellationToken), retrievalRequest, cancellationToken)
                : await retriever.SearchAsync(retrievalRequest, cancellationToken);
            KeywordSearchResult[] results;
            using (var processing = AiTelemetry.ActivitySource.StartActivity("ai.keyword.results.process"))
            {
                processing?.SetTag("search.type", "keyword");
                results = hits.Select((hit, index) => new KeywordSearchResult(hit.Id, hit.DocumentId ?? hit.Id, hit.Title, hit.Content,
                    hit.LexicalScore, index + 1, hit.Metadata, hit.Metadata?.Source)).ToArray();
                processing?.SetTag("search.results.count", results.Length);
            }
            activity?.SetTag("search.results.count", results.Length);
            activity?.SetStatus(ActivityStatusCode.Ok);
            if (results.Length == 0) KeywordSearchTelemetry.ZeroResults.Add(1);
            logger.LogInformation("Keyword search completed. MatchType: {MatchType}, TopK: {TopK}, FilterCount: {FilterCount}, ResultCount: {ResultCount}, DurationMs: {DurationMs}",
                matchType, topK, request.Filters?.CountActiveFilters() ?? 0, results.Length, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return new KeywordSearchResponse(request.Query, "keyword", matchType, results.Length, Stopwatch.GetElapsedTime(started).TotalMilliseconds, results);
        }
        catch (Exception exception) when (exception is KeywordSearchValidationException or InvalidMetadataException)
        {
            status = "invalid";
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = "cancelled";
            throw;
        }
        catch (Exception exception)
        {
            status = "error";
            KeywordSearchTelemetry.Failures.Add(1);
            activity?.SetStatus(ActivityStatusCode.Error);
            activity?.SetTag("error.type", exception.GetType().Name);
            logger.LogWarning("Keyword search failed. ErrorType: {ErrorType}", exception.GetType().Name);
            throw;
        }
        finally
        {
            activity?.SetTag("search.status", status);
            var tags = new TagList { { "status", status }, { "match_type", matchType } };
            KeywordSearchTelemetry.Requests.Add(1, tags);
            KeywordSearchTelemetry.Duration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
        }
    }
}
