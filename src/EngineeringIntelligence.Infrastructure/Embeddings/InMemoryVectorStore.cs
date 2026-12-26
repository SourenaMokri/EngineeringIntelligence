using System.Collections.Concurrent;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Infrastructure;

public sealed class InMemoryVectorStore : IVectorStore
{
    private readonly ConcurrentDictionary<string, VectorDocument> _documents = new();

    public Task UpsertAsync(VectorDocument document, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _documents[document.Id] = document;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SemanticSearchResult>> SearchAsync(
        float[] queryEmbedding,
        int topK,
        double? minimumScore,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var results = new List<SemanticSearchResult>();
        foreach (var document in _documents.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var score = VectorSimilarity.CosineSimilarity(queryEmbedding, document.Embedding);
            if (minimumScore.HasValue && score < minimumScore.Value)
                continue;

            results.Add(new SemanticSearchResult(document.Id, document.Title, document.Content, score));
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
        return Task.FromResult(_documents.Count);
    }
}
