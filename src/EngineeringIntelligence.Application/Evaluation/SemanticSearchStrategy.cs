using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class SemanticSearchStrategy(ISemanticSearchService searchService,
    IOptions<RetrievalEvaluationOptions> options) : IRetrievalStrategy
{
    public string Name => "semantic";

    public Task<IReadOnlyList<string>> SearchAsync(
        string query,
        int topK,
        CancellationToken cancellationToken)
        => SearchAsync(query, topK, null, cancellationToken);

    public async Task<IReadOnlyList<string>> SearchAsync(string query, int topK, MetadataFilter? filters,
        CancellationToken cancellationToken)
    {
        EvaluationValidation.ValidateTopK(topK, options.Value);
        var results = await searchService.RetrieveCandidatesAsync(query, options.Value.CandidateCount, filters, cancellationToken);
        return results.Select(result => result.DocumentId).Distinct(StringComparer.Ordinal).Take(topK).ToArray();
    }
}
