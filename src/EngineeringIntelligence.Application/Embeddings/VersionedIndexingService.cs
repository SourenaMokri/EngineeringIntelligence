using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed record EmbeddingChunk(string Id, string DocumentId, string Content);

public enum IndexingResult { Indexed, Skipped }

public sealed class VersionedIndexingService(
    IEmbeddingVersionResolver versionResolver,
    IVersionedEmbeddingRepository repository,
    IContentHashService hashService,
    IEmbeddingService embeddingService)
{
    public async Task<PreparedEmbedding> PrepareAsync(EmbeddingChunk chunk, EmbeddingProfile profile,
        PreparedEmbedding? existing, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var hash = hashService.CalculateHash(chunk.Content);
        if (existing?.ContentHash == hash) return existing;
        var vector = await embeddingService.GenerateEmbeddingAsync(chunk.Content, profile, token);
        if (vector.Length != profile.Dimensions)
            throw new InvalidOperationException($"Expected {profile.Dimensions} dimensions but received {vector.Length}.");
        return new(chunk.Id, chunk.Content, hash, vector);
    }

    public async Task<IndexingResult> IndexAsync(EmbeddingChunk chunk, string version,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(chunk);
        ArgumentException.ThrowIfNullOrWhiteSpace(chunk.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(chunk.DocumentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(chunk.Content);
        var profile = await versionResolver.GetByVersionAsync(version, cancellationToken);
        var contentHash = hashService.CalculateHash(chunk.Content);
        var existing = await repository.GetAsync(profile.VersionId, chunk.Id, cancellationToken);
        if (existing is not null && existing.DocumentId != chunk.DocumentId)
            throw new DocumentConflictException();
        if (existing?.ContentHash == contentHash) return IndexingResult.Skipped;

        var embedding = await embeddingService.GenerateEmbeddingAsync(chunk.Content, profile, cancellationToken);
        if (embedding.Length != profile.Dimensions)
            throw new InvalidOperationException($"Expected {profile.Dimensions} dimensions but received {embedding.Length}.");
        var now = DateTimeOffset.UtcNow;
        await repository.UpsertAsync(new VersionedEmbedding(existing?.Id ?? Guid.NewGuid(), profile.VersionId,
            chunk.DocumentId, chunk.Id, contentHash, embedding, existing?.CreatedAt ?? now, now), cancellationToken);
        return IndexingResult.Indexed;
    }
}
