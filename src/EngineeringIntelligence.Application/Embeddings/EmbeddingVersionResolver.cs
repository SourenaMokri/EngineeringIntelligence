using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class EmbeddingVersionResolver(IEmbeddingVersionRepository repository) : IEmbeddingVersionResolver
{
    public async Task<EmbeddingProfile> GetActiveAsync(CancellationToken cancellationToken = default)
    {
        var version = await repository.GetActiveAsync(cancellationToken)
            ?? throw new InvalidOperationException("No active embedding version exists.");
        return Map(version);
    }

    public async Task<EmbeddingProfile> GetByVersionAsync(string version, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        var result = await repository.GetByVersionAsync(version, cancellationToken)
            ?? throw new KeyNotFoundException($"Embedding version {version} was not found.");
        return Map(result);
    }

    private static EmbeddingProfile Map(EmbeddingVersion version)
        => new(version.Id, version.Version, version.ModelId, version.Dimensions, version.Normalize)
        {
            ChunkSize = version.ChunkSize,
            ChunkOverlap = version.ChunkOverlap,
            ChunkingStrategy = version.ChunkingStrategy,
            PreprocessingVersion = version.PreprocessingVersion,
            DistanceMetric = version.DistanceMetric
        };
}
