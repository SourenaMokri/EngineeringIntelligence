using System.Text.Json;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Infrastructure;

public sealed class FileSemanticCacheEvaluationDataset : ISemanticCacheEvaluationDataset
{
    public async Task<IReadOnlyList<SemanticCacheEvaluationPair>> LoadAsync(CancellationToken token)
    {
        await using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "EvaluationData", "semantic-cache-evaluation.json"));
        var pairs = await JsonSerializer.DeserializeAsync<List<SemanticCacheEvaluationPair>>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web), token)
            ?? throw new InvalidDataException("Missing cache evaluation pairs.");
        if (pairs.Count is < 50 or > 200 || pairs.Select(p => p.Id).Distinct().Count() != pairs.Count
            || pairs.Any(p => string.IsNullOrWhiteSpace(p.Question) || string.IsNullOrWhiteSpace(p.Candidate)
                || p.Question.Length > 2000 || p.Candidate.Length > 2000)) throw new InvalidDataException("Invalid cache evaluation dataset.");
        return pairs;
    }
}
