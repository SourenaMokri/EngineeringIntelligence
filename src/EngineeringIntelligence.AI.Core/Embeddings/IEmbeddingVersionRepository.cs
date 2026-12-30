namespace EngineeringIntelligence.AI.Core;

public interface IEmbeddingVersionRepository
{
    Task<EmbeddingVersion?> GetActiveAsync(CancellationToken cancellationToken = default);

    Task<EmbeddingVersion?> GetByVersionAsync(string version, CancellationToken cancellationToken = default);
}
