using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class RagRetriever(IHybridSearchService search, RerankingService reranking,
    ITenantContext tenant, IOptions<RagOptions> options) : IRagRetriever
{
    public async Task<IReadOnlyList<RagEvidence>> RetrieveAsync(
        RagRetrievalRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        using var activity = AiTelemetry.ActivitySource.StartActivity("rag.retrieve");
        activity?.SetTag("rag.reranking.enabled", request.EnableReranking);
        try
        {
            if (string.IsNullOrWhiteSpace(request.Query) || request.Query.Length > options.Value.MaxQuestionLength)
                throw new RagValidationException("A nonempty query within the configured question limit is required.");
            if (request.TopK < 1 || request.TopK > options.Value.MaxTopK)
                throw new RagValidationException($"TopK must be between 1 and {options.Value.MaxTopK}.");
            _ = tenant.TenantId;
            var candidateCount = request.EnableReranking ? options.Value.CandidateCount : request.TopK;
            var response = await search.SearchAsync(
                new HybridSearchRequest(request.Query, candidateCount, request.Filters), cancellationToken);
            activity?.SetTag("rag.candidates.count", response.Results.Count);
            activity?.SetTag("rag.retrieval.partial", response.IsPartial);
            if (!request.EnableReranking || response.Results.Count == 0)
            {
                activity?.SetStatus(ActivityStatusCode.Ok);
                return response.Results.Take(request.TopK).Select(result => Evidence(result)).ToArray();
            }

            var candidates = response.Results.Select((result, index) => new RerankCandidate(
                result.ChunkId, result.Content, result.FusionScore, index + 1)).ToArray();
            var reranked = await reranking.RerankAsync(request.Query, candidates,
                options.Value.Reranker, request.TopK, cancellationToken);
            // Chunk IDs are unique within the version pinned by hybrid retrieval.
            var originals = response.Results.ToDictionary(result => result.ChunkId, StringComparer.Ordinal);
            activity?.SetStatus(ActivityStatusCode.Ok);
            return reranked.Results.Select(result => Evidence(originals[result.ChunkId], result.RelevanceScore)).ToArray();
        }
        catch (Exception exception)
        {
            activity?.SetTag("error.type", exception.GetType().Name);
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }
    }

    private static RagEvidence Evidence(HybridSearchResult result, double? rerankScore = null)
        => new(result.DocumentId, result.ChunkId, result.Title, result.Content,
            result.FusionScore, rerankScore, result.Metadata);
}
