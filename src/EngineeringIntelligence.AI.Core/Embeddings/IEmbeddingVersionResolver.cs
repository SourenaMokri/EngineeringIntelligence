namespace EngineeringIntelligence.AI.Core;

public interface IEmbeddingVersionResolver
{
    Task<EmbeddingProfile> GetActiveAsync(CancellationToken cancellationToken = default);

    Task<EmbeddingProfile> GetByVersionAsync(string version, CancellationToken cancellationToken = default);
}
