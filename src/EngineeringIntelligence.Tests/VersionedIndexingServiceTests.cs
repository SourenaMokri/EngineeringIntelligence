using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class VersionedIndexingServiceTests
{
    [Fact]
    public async Task Index_RejectsWrongDimensionsWithoutSavingEmbedding()
    {
        var repository = new Repository();
        var profile = new EmbeddingProfile(Guid.NewGuid(), "v2", "model", 3, false);
        var service = new VersionedIndexingService(new Resolver(profile), repository,
            new ContentHashService(), new Embeddings());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.IndexAsync(new EmbeddingChunk("doc-001/chunk-01", "doc-001", "content"), "v2"));
        Assert.Null(repository.Saved);
    }

    [Fact]
    public async Task Search_ResolvesActiveProfileAndPassesVersionAndTextIdsThrough()
    {
        var profile = new EmbeddingProfile(Guid.NewGuid(), "v2", "model", 2, false);
        var repository = new Repository();
        var embeddings = new Embeddings();
        var tenant = new TestTenantContext();
        var context = new EmbeddingRetrievalContext(new Resolver(profile), Options.Create(new EmbeddingVersioningOptions { Enabled = true }));
        var service = new SemanticSearchService(embeddings, new InMemoryVectorStore(tenant), tenant,
            NullLogger<SemanticSearchService>.Instance, context, repository);
        var result = Assert.Single(await service.RetrieveCandidatesAsync("query", 1, null, CancellationToken.None));
        Assert.Equal(profile, embeddings.Profile);
        Assert.Equal(profile.VersionId, repository.SearchedVersion);
        Assert.Equal("doc-001", result.DocumentId);
        Assert.Equal("doc-001/chunk-01", result.ChunkId);
        var metrics = RetrievalMetricsCalculator.Calculate([result.DocumentId], [new RelevantDocument("doc-001", 3)], 1);
        Assert.Equal(1, metrics.Recall);
    }

    [Fact]
    public async Task Index_UsesProfileAndStringIdentifiersAndSkipsUnchangedContent()
    {
        var profile = new EmbeddingProfile(Guid.NewGuid(), "v2", "model", 2, false);
        var resolver = new Resolver(profile);
        var repository = new Repository();
        var embeddings = new Embeddings();
        var service = new VersionedIndexingService(resolver, repository, new ContentHashService(), embeddings);
        var chunk = new EmbeddingChunk("doc-001/chunk-01", "doc-001", "content");
        Assert.Equal(IndexingResult.Indexed, await service.IndexAsync(chunk, "v2"));
        var first = repository.Saved!;
        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.Equal(profile.VersionId, first.EmbeddingVersionId);
        Assert.Equal(chunk.Id, first.ChunkId);
        Assert.Equal(chunk.DocumentId, first.DocumentId);
        Assert.Equal(profile, embeddings.Profile);
        Assert.Equal(IndexingResult.Skipped, await service.IndexAsync(chunk, "v2"));
        Assert.Equal(1, embeddings.Calls);
        Assert.Equal(IndexingResult.Indexed, await service.IndexAsync(chunk with { Content = "updated" }, "v2"));
        Assert.Equal(first.Id, repository.Saved!.Id);
        Assert.Equal(first.CreatedAt, repository.Saved.CreatedAt);
        Assert.NotEqual(first.ContentHash, repository.Saved.ContentHash);
        Assert.Equal(2, embeddings.Calls);
    }

    [Fact]
    public async Task Resolver_MapsBothLookupsAndRejectsMissingVersions()
    {
        var version = new EmbeddingVersion
        {
            Version = "v1",
            ModelId = "model",
            Dimensions = 256,
            Normalize = true,
            ChunkingStrategy = "Fixed",
            PreprocessingVersion = "v1"
        };
        var resolver = new EmbeddingVersionResolver(new Versions(version));
        var profile = await resolver.GetActiveAsync();
        Assert.Equal(version.Id, profile.VersionId);
        Assert.Equal(version.ChunkingStrategy, profile.ChunkingStrategy);
        Assert.Equal(profile, await resolver.GetByVersionAsync("v1"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => resolver.GetByVersionAsync("missing"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new EmbeddingVersionResolver(new Versions(null)).GetActiveAsync());
    }

    [Theory]
    [InlineData("", "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855")]
    [InlineData("abc", "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
    public void Hash_UsesSha256(string content, string expected)
        => Assert.Equal(expected, new ContentHashService().CalculateHash(content));

    private sealed class Versions(EmbeddingVersion? version) : IEmbeddingVersionRepository
    {
        public Task<EmbeddingVersion?> GetActiveAsync(CancellationToken cancellationToken = default) => Task.FromResult(version);
        public Task<EmbeddingVersion?> GetByVersionAsync(string name, CancellationToken cancellationToken = default)
            => Task.FromResult(version?.Version == name ? version : null);
    }

    private sealed class Resolver(EmbeddingProfile profile) : IEmbeddingVersionResolver
    {
        public Task<EmbeddingProfile> GetActiveAsync(CancellationToken cancellationToken = default) => Task.FromResult(profile);
        public Task<EmbeddingProfile> GetByVersionAsync(string version, CancellationToken cancellationToken = default) => Task.FromResult(profile);
    }

    private sealed class Repository : IVersionedEmbeddingRepository
    {
        public VersionedEmbedding? Saved { get; private set; }
        public Guid? SearchedVersion { get; private set; }
        public Task<IReadOnlyList<SearchCandidate>> SearchAsync(Guid versionId, float[] queryEmbedding, int topK,
            CancellationToken cancellationToken = default)
        {
            SearchedVersion = versionId;
            return Task.FromResult<IReadOnlyList<SearchCandidate>>([new("doc-001/chunk-01", "doc-001", "content", 1)]);
        }
        public Task<VersionedEmbedding?> GetAsync(Guid versionId, string chunkId, CancellationToken cancellationToken = default)
            => Task.FromResult(Saved?.EmbeddingVersionId == versionId && Saved.ChunkId == chunkId ? Saved : null);
        public Task UpsertAsync(VersionedEmbedding embedding, CancellationToken cancellationToken = default)
        {
            Saved = embedding;
            return Task.CompletedTask;
        }
    }

    private sealed class Embeddings : IEmbeddingService
    {
        public int Calls { get; private set; }
        public EmbeddingProfile? Profile { get; private set; }
        public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("A profile is required.");
        public Task<EmbeddingResult> EmbedAsync(string text, EmbeddingProfile profile, CancellationToken cancellationToken = default)
        {
            Calls++;
            Profile = profile;
            return Task.FromResult(new EmbeddingResult(profile.ModelId, [1, 0], 1, 0));
        }
    }
}
