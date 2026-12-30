using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class RerankedSearchStrategy(
    IHybridSearchService searchService,
    RerankingService rerankingService,
    IOptions<RetrievalEvaluationOptions> options) : IRetrievalStrategy
{
    public string Name => "reranked";

    public Task<IReadOnlyList<string>> SearchAsync(string query, int topK, CancellationToken cancellationToken)
        => SearchAsync(query, topK, null, cancellationToken);

    public async Task<IReadOnlyList<string>> SearchAsync(string query, int topK, MetadataFilter? filters,
        CancellationToken cancellationToken)
    {
        EvaluationValidation.ValidateTopK(topK, options.Value);
        var candidateCount = options.Value.CandidateCount;
        var response = await searchService.SearchAsync(new HybridSearchRequest(query, candidateCount, filters), cancellationToken);
        if (response.IsPartial) throw new RetrievalUnavailableException("Evaluation requires complete hybrid retrieval.");
        var candidates = response.Results.Select((result, index) => new RerankCandidate(
            result.ChunkId, result.Content, result.FusionScore, index + 1)).ToArray();
        var reranked = await rerankingService.RerankAsync(query, candidates,
            RerankerType.Bedrock, candidateCount, cancellationToken);
        if (reranked.FallbackUsed)
            throw new RetrievalUnavailableException("Evaluation cannot score a fallback as Bedrock reranking.");
        var documentIds = response.Results.ToDictionary(result => result.ChunkId, result => result.DocumentId,
            StringComparer.Ordinal);
        return reranked.Results.Select(result => documentIds[result.ChunkId])
            .Distinct(StringComparer.Ordinal).Take(topK).ToArray();
    }
}
