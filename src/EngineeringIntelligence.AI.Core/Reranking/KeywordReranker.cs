using System.Text.RegularExpressions;

namespace EngineeringIntelligence.AI.Core;

public sealed class KeywordReranker : IReranker
{
    public Task<IReadOnlyList<RerankedResult>> RerankAsync(
        string query,
        IReadOnlyList<RerankCandidate> candidates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidates);
        cancellationToken.ThrowIfCancellationRequested();
        var queryTerms = Tokenize(query);

        var scores = candidates.Select(candidate =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var documentTerms = Tokenize(candidate.Content);
            var matchedTerms = queryTerms.Count(documentTerms.Contains);
            var score = queryTerms.Count == 0 ? 0 : (double)matchedTerms / queryTerms.Count;
            return new { Candidate = candidate, Score = score };
        });

        IReadOnlyList<RerankedResult> results = scores
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Candidate.OriginalRank)
            .Select((item, index) => new RerankedResult(
                item.Candidate.ChunkId,
                item.Candidate.Content,
                item.Candidate.RetrievalScore,
                item.Score,
                item.Candidate.OriginalRank,
                index + 1))
            .ToList();

        return Task.FromResult(results);
    }

    private static HashSet<string> Tokenize(string text)
        => Regex.Matches(text, @"[\p{L}\p{N}_]+")
            .Select(match => match.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
