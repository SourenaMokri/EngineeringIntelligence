using System.Diagnostics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class EmbeddingComparisonService(
    IEmbeddingService embeddingService,
    ILogger<EmbeddingComparisonService> logger) : IEmbeddingComparisonService
{
    public async Task<CompareEmbeddingsResponse> CompareAsync(
        string text1,
        string text2,
        CancellationToken cancellationToken)
    {
        ValidateText(text1, nameof(text1));
        ValidateText(text2, nameof(text2));
        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();

        var embeddingTask1 = embeddingService.EmbedAsync(text1, cancellationToken);
        var embeddingTask2 = embeddingService.EmbedAsync(text2, cancellationToken);
        var embeddings = await Task.WhenAll(embeddingTask1, embeddingTask2);
        var vector1 = embeddings[0].Embedding;
        var vector2 = embeddings[1].Embedding;
        var similarity = VectorSimilarity.CosineSimilarity(vector1, vector2);
        var distance = 1d - similarity;

        stopwatch.Stop();
        logger.LogInformation(
            "Embedding comparison completed. Dimensions: {Dimensions}, Similarity: {Similarity}, DurationMs: {DurationMs}",
            vector1.Length, similarity, stopwatch.ElapsedMilliseconds);

        return new CompareEmbeddingsResponse(similarity, distance, vector1.Length);
    }

    private static void ValidateText(string text, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text, parameterName);
        if (text.Length > 5000)
            throw new ArgumentException("Comparison input exceeds 5,000 characters.", parameterName);
    }
}
