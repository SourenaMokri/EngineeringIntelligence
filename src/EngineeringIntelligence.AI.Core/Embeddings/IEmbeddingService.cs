namespace EngineeringIntelligence.AI.Core;

public interface IEmbeddingService
{
    Task<EmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default);

    Task<EmbeddingResult> EmbedAsync(string text, EmbeddingProfile profile, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This embedding provider does not support explicit profiles.");

    async Task<float[]> GenerateEmbeddingAsync(string text, EmbeddingProfile profile, CancellationToken cancellationToken = default)
        => (await EmbedAsync(text, profile, cancellationToken)).Embedding;
}
