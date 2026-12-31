using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class ReciprocalRankFusionService(IOptions<HybridSearchOptions> options) : IRankFusionService
{
    private readonly HybridSearchOptions _options = options.Value;

    public IReadOnlyList<HybridSearchResult> Fuse(IReadOnlyList<SearchCandidate> semanticResults,
        IReadOnlyList<SearchCandidate> keywordResults, int topK, bool includeDiagnostics)
    {
        ArgumentNullException.ThrowIfNull(semanticResults);
        ArgumentNullException.ThrowIfNull(keywordResults);
        if (topK is < 1 or > 20) throw new ArgumentOutOfRangeException(nameof(topK));
        var semantic = BuildRankMap(semanticResults);
        var keyword = BuildRankMap(keywordResults);
        var results = new List<HybridSearchResult>();
        foreach (var chunkId in semantic.Keys.Union(keyword.Keys, StringComparer.Ordinal))
        {
            semantic.TryGetValue(chunkId, out var s);
            keyword.TryGetValue(chunkId, out var k);
            var candidate = s?.Candidate ?? k!.Candidate;
            var semanticContribution = s is null ? 0 : _options.SemanticWeight / (_options.RrfK + (double)s.Rank);
            var keywordContribution = k is null ? 0 : _options.KeywordWeight / (_options.RrfK + (double)k.Rank);
            var diagnostics = includeDiagnostics ? new SearchResultDiagnostics(s?.Rank, k?.Rank,
                s?.Candidate.Score, k?.Candidate.Score, semanticContribution, keywordContribution) : null;
            results.Add(new HybridSearchResult(candidate.ChunkId, candidate.DocumentId, candidate.Content,
                semanticContribution + keywordContribution, diagnostics)
            { Title = candidate.Title, Metadata = candidate.Metadata });
        }
        return results.OrderByDescending(result => result.FusionScore).ThenBy(result => result.ChunkId, StringComparer.Ordinal).Take(topK).ToArray();
    }

    private static Dictionary<string, RankedCandidate> BuildRankMap(IReadOnlyList<SearchCandidate> candidates)
        => candidates.DistinctBy(candidate => candidate.ChunkId, StringComparer.Ordinal)
            .Select((candidate, index) => new RankedCandidate(candidate, index + 1))
            .ToDictionary(item => item.Candidate.ChunkId, StringComparer.Ordinal);

    private sealed record RankedCandidate(SearchCandidate Candidate, int Rank);
}
