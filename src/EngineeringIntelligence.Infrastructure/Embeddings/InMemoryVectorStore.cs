using System.Collections.Concurrent;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Infrastructure;

public sealed class InMemoryVectorStore(ITenantContext tenantContext) : IVectorStore
{
    private readonly ConcurrentDictionary<string, VectorDocument> _documents = new();

    public Task<IReadOnlyList<SemanticSearchResult>> SearchCandidatesAsync(float[] queryEmbedding, int candidateK,
        CancellationToken cancellationToken, MetadataFilter? filters = null)
    {
        CandidateRetrievalLimits.Validate(candidateK);
        return SearchAsync(queryEmbedding, candidateK, null, cancellationToken, filters);
    }

    public Task UpsertAsync(VectorDocument document, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenantId = tenantContext.TenantId;
        if (document.TenantId != tenantId) throw new DocumentConflictException();
        MetadataJson.Validate(document.Metadata);
        _ = VectorSimilarity.CosineSimilarity(document.Embedding, document.Embedding);
        _documents.AddOrUpdate(document.Id, document, (_, existing) =>
            existing.TenantId == tenantId ? document : throw new DocumentConflictException());
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SemanticSearchResult>> SearchAsync(
        float[] queryEmbedding,
        int topK,
        double? minimumScore,
        CancellationToken cancellationToken,
        MetadataFilter? filters = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        MetadataJson.ValidateFilters(filters);
        var tenantId = tenantContext.TenantId;
        var results = new List<SemanticSearchResult>();
        foreach (var document in _documents.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.TenantId != tenantId || filters?.Matches(document.Metadata) == false) continue;
            var score = VectorSimilarity.CosineSimilarity(queryEmbedding, document.Embedding);
            if (minimumScore.HasValue && score < minimumScore.Value)
                continue;

            results.Add(new SemanticSearchResult(document.Id, document.Title, document.Content, score, document.Metadata ?? new DocumentMetadata()));
        }

        IReadOnlyList<SemanticSearchResult> rankedResults = results
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .Take(topK)
            .ToList();
        return Task.FromResult(rankedResults);
    }

    public Task<int> CountAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenantId = tenantContext.TenantId;
        return Task.FromResult(_documents.Values.Count(document => document.TenantId == tenantId));
    }
}
