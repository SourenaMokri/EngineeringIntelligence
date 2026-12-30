using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class HybridSearchStrategy(IHybridSearchService searchService,
    IOptions<RetrievalEvaluationOptions> options) : IRetrievalStrategy
{
    public string Name => "hybrid";

    public Task<IReadOnlyList<string>> SearchAsync(string query, int topK, CancellationToken cancellationToken)
        => SearchAsync(query, topK, null, cancellationToken);

    public async Task<IReadOnlyList<string>> SearchAsync(string query, int topK, MetadataFilter? filters,
        CancellationToken cancellationToken)
    {
        EvaluationValidation.ValidateTopK(topK, options.Value);
        var response = await searchService.SearchAsync(new HybridSearchRequest(query, options.Value.CandidateCount, filters), cancellationToken);
        if (response.IsPartial) throw new RetrievalUnavailableException("Evaluation requires complete hybrid retrieval.");
        return response.Results.Select(result => result.DocumentId).Distinct(StringComparer.Ordinal).Take(topK).ToArray();
    }
}
