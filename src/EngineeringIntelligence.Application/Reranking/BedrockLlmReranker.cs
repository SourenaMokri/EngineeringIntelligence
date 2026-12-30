using System.Text.Json;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class BedrockLlmReranker(IRerankingModel model) : IReranker
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<RerankedResult>> RerankAsync(
        string query,
        IReadOnlyList<RerankCandidate> candidates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidates);
        cancellationToken.ThrowIfCancellationRequested();
        if (candidates.Count == 0)
            return [];

        var input = new
        {
            query,
            candidates = candidates.Select((candidate, index) => new
            {
                id = index + 1,
                content = candidate.Content
            })
        };
        var response = await model.GenerateAsync(LlmRerankPrompts.SystemPrompt,
            JsonSerializer.Serialize(input, JsonOptions), cancellationToken);
        var parsed = JsonSerializer.Deserialize<LlmRerankResponse>(response, JsonOptions);
        if (parsed?.Results is null)
            throw new InvalidDataException("Invalid reranking response.");

        ValidateScores(parsed.Results, candidates.Count);
        var scores = parsed.Results.ToDictionary(item => item.Id, item => item.Score);
        return candidates
            .Select((candidate, index) => new { Candidate = candidate, Score = scores[index + 1] })
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Candidate.OriginalRank)
            .Select((item, index) => new RerankedResult(
                item.Candidate.ChunkId, item.Candidate.Content, item.Candidate.RetrievalScore,
                item.Score, item.Candidate.OriginalRank, index + 1))
            .ToList();
    }

    private static void ValidateScores(IReadOnlyList<LlmRelevanceScore> scores, int candidateCount)
    {
        if (scores.Count != candidateCount)
            throw new InvalidDataException("Unexpected number of relevance scores.");

        var ids = new HashSet<int>();
        foreach (var item in scores)
        {
            if (item is null || item.Id < 1 || item.Id > candidateCount || !ids.Add(item.Id))
                throw new InvalidDataException("Invalid or duplicate candidate ID.");
            if (!double.IsFinite(item.Score) || item.Score < 0 || item.Score > 1)
                throw new InvalidDataException("Invalid relevance score.");
        }
    }
}
