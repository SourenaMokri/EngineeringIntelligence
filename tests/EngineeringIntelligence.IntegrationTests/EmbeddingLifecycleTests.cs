using System.Net;
using System.Net.Http.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Pgvector;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed partial class PostgresVectorSearchTests
{
    private async Task<PostgresEmbeddingVersionRepository> Lifecycle(bool seed = true)
    {
        await ApplyEmbeddingMigration("006-embedding-versions.up.sql");
        await ApplyEmbeddingMigration("007-versioned-embeddings.up.sql");
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.up.sql");
        if (seed) await Store().UpsertAsync(new VectorDocument("doc-001", "Payment", "payment timeout", Vector(1, 0), "tenant-a",
            new DocumentMetadata(Service: "payments")), CancellationToken.None);
        await ApplyEmbeddingMigration("009-embedding-index-lifecycle.up.sql");
        await ApplyEmbeddingMigration("010-register-existing-v1.up.sql");
        return new PostgresEmbeddingVersionRepository(_source);
    }

    private static CreateEmbeddingVersionRequest VersionRequest(string name = "v2", int dimensions = 256, int size = 500)
        => new(name, "amazon.titan-embed-text-v2:0", dimensions, true, size, 0, "FixedCharacters");

    private ReindexJobProcessor Processor(IEmbeddingIndexStore store, ProfileEmbeddings embeddings)
    {
        var resolver = new EmbeddingVersionResolver(store);
        var indexer = new VersionedIndexingService(resolver, new PostgresVersionedEmbeddingRepository(_source, _tenant), new ContentHashService(), embeddings);
        return new(store, resolver, new EmbeddingChunker(), indexer, Options.Create(new EmbeddingVersioningOptions
        { BatchSize = 1, Concurrency = 2 }), NullLogger<ReindexJobProcessor>.Instance);
    }

    private async Task Run(IEmbeddingIndexStore store, ProfileEmbeddings embeddings, string version = "v2")
    {
        await store.QueueAsync(version, "tenant-a", new ReindexRequest(), CancellationToken.None);
        var job = await store.ClaimAsync(Guid.NewGuid(), 180, CancellationToken.None);
        Assert.NotNull(job);
        await Processor(store, embeddings).ProcessAsync(job, CancellationToken.None);
    }

    private static async Task Gate(IEmbeddingIndexStore store, Guid versionId, bool passed = true)
    {
        var stamp = await store.StampAsync(versionId, CancellationToken.None);
        var report = new EvaluationReport("semantic", 1, 1, new EvaluationSummary(1, 1, 1, 1, 1, 1, 1), [])
        { DatasetFingerprint = "fixture", QualityGates = new(passed, passed ? [] : ["fixture_failure"]) };
        await store.SaveEvaluationAsync(versionId, "tenant-a", stamp, [report], CancellationToken.None);
    }

    [PostgresFact]
    public async Task Lifecycle_RegistersLegacyWithoutRegenerationAndFreezesConfigurationAndDimensions()
    {
        var store = await Lifecycle();
        await ApplyEmbeddingMigration("010-register-existing-v1.up.sql");
        var v1 = await store.GetActiveAsync();
        Assert.Equal("v1", v1!.Version);
        var repository = new PostgresVersionedEmbeddingRepository(_source, _tenant);
        var saved = await repository.GetAsync(v1.Id, "doc-001");
        Assert.Equal(Vector(1, 0), saved!.Embedding);
        Assert.Equal(new ContentHashService().CalculateHash("Payment\npayment timeout"), saved.ContentHash);
        var v2 = await store.CreateAsync(VersionRequest(), CancellationToken.None);
        await Assert.ThrowsAsync<EmbeddingVersionConflictException>(() => store.CreateAsync(VersionRequest(), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateAsync(VersionRequest("bad", 123), CancellationToken.None));
        await store.QueueAsync("v2", "tenant-a", new ReindexRequest(), CancellationToken.None);
        await using (var update = _source.CreateCommand("UPDATE embedding_versions SET dimensions=512 WHERE version='v2'"))
            await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
        var bad = saved with { Id = Guid.NewGuid(), EmbeddingVersionId = v2.Id, ChunkId = "wrong-size" };
        var error = await Assert.ThrowsAsync<PostgresException>(() => repository.UpsertAsync(bad));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("v1", (await store.GetActiveAsync())!.Version);
    }

    [PostgresFact]
    public async Task Lifecycle_IncrementalIndexIsIdempotentAndRemovesObsoleteChunks()
    {
        var store = await Lifecycle();
        var version = await store.CreateAsync(VersionRequest(size: 10), CancellationToken.None);
        var embeddings = new ProfileEmbeddings();
        await Run(store, embeddings);
        var calls = embeddings.Calls;
        Assert.True(calls > 1);
        var stamp = await store.StampAsync(version.Id, CancellationToken.None);
        await Run(store, embeddings);
        Assert.Equal(calls, embeddings.Calls);
        Assert.Equal(stamp, await store.StampAsync(version.Id, CancellationToken.None));
        await using (var update = _source.CreateCommand("UPDATE vector_documents SET title='T',content='short' WHERE id='doc-001'"))
            await update.ExecuteNonQueryAsync();
        await Run(store, embeddings);
        var chunks = await store.ExistingAsync(version.Id, "doc-001", CancellationToken.None);
        Assert.Single(chunks);
        Assert.Equal("T\nshort", chunks.Values.Single().Content);
        Assert.Equal("Completed", (await store.ProgressAsync("v2", "tenant-a", CancellationToken.None))!.Status);
    }

    [PostgresFact]
    public async Task Lifecycle_ReconcilesUpdatesAndDeletionWhileEmbeddingIsInFlight()
    {
        var store = await Lifecycle();
        var version = await store.CreateAsync(VersionRequest(), CancellationToken.None);
        var embeddings = new ProfileEmbeddings();
        var changed = false;
        embeddings.Before = async _ =>
        {
            if (changed) return;
            changed = true;
            await using var update = _source.CreateCommand("UPDATE vector_documents SET content='new revision' WHERE id='doc-001'");
            await update.ExecuteNonQueryAsync();
        };
        await Run(store, embeddings);
        var saved = (await store.ExistingAsync(version.Id, "doc-001", CancellationToken.None)).Values.Single();
        Assert.Contains("new revision", saved.Content);
        Assert.Equal(2, embeddings.Calls);
        await store.CreateAsync(VersionRequest("v3"), CancellationToken.None);
        embeddings.Before = async _ =>
        {
            await using var delete = _source.CreateCommand("DELETE FROM vector_documents WHERE id='doc-001'");
            await delete.ExecuteNonQueryAsync();
        };
        await Run(store, embeddings, "v3");
        await using var count = _source.CreateCommand("SELECT count(*) FROM versioned_embeddings");
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task Lifecycle_RecoversExpiredLeaseFencesStaleWorkersAndPreventsDuplicateJobs()
    {
        var store = await Lifecycle();
        await store.CreateAsync(VersionRequest(), CancellationToken.None);
        var first = await store.QueueAsync("v2", "tenant-a", new ReindexRequest(), CancellationToken.None);
        var duplicate = await store.QueueAsync("v2", "tenant-a", new ReindexRequest(), CancellationToken.None);
        Assert.Equal(first.Id, duplicate.Id);
        var abandoned = (await store.ClaimAsync(Guid.NewGuid(), 180, CancellationToken.None))!;
        var document = Assert.Single(await store.BatchAsync(abandoned, 1, CancellationToken.None));
        await using (var expire = _source.CreateCommand("UPDATE embedding_reindex_jobs SET lease_until=now()-interval '1 second'"))
            await expire.ExecuteNonQueryAsync();
        var recovered = (await store.ClaimAsync(Guid.NewGuid(), 180, CancellationToken.None))!;
        Assert.Equal(abandoned.Id, recovered.Id);
        Assert.NotEqual(abandoned.Owner, recovered.Owner);
        Assert.False(await store.CommitAsync(abandoned, document, [new("chunk", "old", new string('a', 64), ProfileEmbeddings.Unit(256))], 0, CancellationToken.None));
        await Processor(store, new ProfileEmbeddings()).ProcessAsync(recovered, CancellationToken.None);
        Assert.Equal("Completed", (await store.ProgressAsync("v2", "tenant-a", CancellationToken.None))!.Status);
    }

    [PostgresFact]
    public async Task Lifecycle_FailedChunksCanBeRetriedAndCancellationIsDurable()
    {
        var store = await Lifecycle();
        await store.CreateAsync(VersionRequest(), CancellationToken.None);
        var embeddings = new ProfileEmbeddings { Before = _ => throw new InvalidOperationException("private content must not be stored") };
        await Run(store, embeddings);
        var failed = (await store.ProgressAsync("v2", "tenant-a", CancellationToken.None))!;
        Assert.Equal("Failed", failed.Status);
        Assert.Equal(1, failed.Failed);
        await using (var error = _source.CreateCommand("SELECT error FROM embedding_failed_chunks"))
            Assert.Equal("InvalidOperationException", await error.ExecuteScalarAsync());
        embeddings.Before = null;
        await Run(store, embeddings);
        Assert.Equal("Completed", (await store.ProgressAsync("v2", "tenant-a", CancellationToken.None))!.Status);
        await store.QueueAsync("v2", "tenant-a", new ReindexRequest(), CancellationToken.None);
        var lease = (await store.ClaimAsync(Guid.NewGuid(), 180, CancellationToken.None))!;
        await store.QueueAsync("v2", "tenant-a", new ReindexRequest(Cancel: true), CancellationToken.None);
        Assert.False(await store.RenewAsync(lease, 180, CancellationToken.None));
        Assert.Equal("Cancelled", (await store.ProgressAsync("v2", "tenant-a", CancellationToken.None))!.Status);
    }

    [PostgresFact]
    public async Task Lifecycle_RejectsFailedOrStaleGatesAndSupportsActivationAndSynchronizedRollback()
    {
        var store = await Lifecycle();
        var v1 = (await store.GetActiveAsync())!;
        var v2 = await store.CreateAsync(VersionRequest(), CancellationToken.None);
        await Assert.ThrowsAsync<EmbeddingVersionConflictException>(() => store.SwitchAsync("v2", "tenant-a", false, ["semantic"], CancellationToken.None));
        await Run(store, new ProfileEmbeddings());
        await Gate(store, v2.Id, false);
        await Assert.ThrowsAsync<EmbeddingVersionConflictException>(() => store.SwitchAsync("v2", "tenant-a", false, ["semantic"], CancellationToken.None));
        await Gate(store, v2.Id);
        await using (var metadata = _source.CreateCommand("UPDATE vector_documents SET metadata=metadata || '{\"category\":\"updated\"}'::jsonb WHERE id='doc-001'"))
            await metadata.ExecuteNonQueryAsync();
        await Run(store, new ProfileEmbeddings());
        await Assert.ThrowsAsync<EmbeddingVersionConflictException>(() => store.SwitchAsync("v2", "tenant-a", false, ["semantic"], CancellationToken.None));
        await Gate(store, v2.Id);
        await store.SwitchAsync("v2", "tenant-a", false, ["semantic"], CancellationToken.None);
        Assert.Equal(v2.Id, (await store.GetActiveAsync())!.Id);
        await using (var update = _source.CreateCommand("UPDATE vector_documents SET content='updated content' WHERE id='doc-001'"))
            await update.ExecuteNonQueryAsync();
        await Assert.ThrowsAsync<EmbeddingVersionConflictException>(() => store.SwitchAsync("v1", "tenant-a", true, ["semantic"], CancellationToken.None));
        await Run(store, new ProfileEmbeddings(), "v1");
        await Gate(store, v1.Id);
        await store.SwitchAsync("v1", "tenant-a", true, ["semantic"], CancellationToken.None);
        Assert.Equal(v1.Id, (await store.GetActiveAsync())!.Id);
        await using var active = _source.CreateCommand("SELECT count(*) FROM embedding_versions WHERE status='Active'");
        Assert.Equal(1L, await active.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task Lifecycle_SearchPinsVersionAcrossConcurrentActivationAndPreservesFilters()
    {
        var store = await Lifecycle();
        var v2 = await store.CreateAsync(VersionRequest(), CancellationToken.None);
        await Run(store, new ProfileEmbeddings());
        await Gate(store, v2.Id);
        var embeddings = new ProfileEmbeddings();
        var switched = false;
        embeddings.Before = async _ =>
        {
            if (switched) return;
            switched = true;
            await store.SwitchAsync("v2", "tenant-a", false, ["semantic"], CancellationToken.None);
        };
        var context = new EmbeddingRetrievalContext(new EmbeddingVersionResolver(store), Options.Create(new EmbeddingVersioningOptions { Enabled = true }));
        var service = new SemanticSearchService(embeddings, Store(), _tenant, NullLogger<SemanticSearchService>.Instance,
            context, new PostgresVersionedEmbeddingRepository(_source, _tenant), store);
        var oldResults = await service.RetrieveCandidatesAsync("payment", 5, new MetadataFilter(Service: "payments"), CancellationToken.None);
        Assert.Equal("doc-001", Assert.Single(oldResults).ChunkId);
        var newResults = await service.RetrieveCandidatesAsync("payment", 5, new MetadataFilter(Service: "payments"), CancellationToken.None);
        Assert.NotEqual("doc-001", Assert.Single(newResults).ChunkId);
        Assert.Empty(await service.RetrieveCandidatesAsync("payment", 5, new MetadataFilter(Service: "other"), CancellationToken.None));
    }

    [PostgresFact]
    public async Task Lifecycle_ManagementApiComparesVersionsAndPersistsEvaluatedRevision()
    {
        var store = await Lifecycle();
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.AddSingleton<IEmbeddingVersionRepository>(store);
                services.AddSingleton<IEmbeddingIndexStore>(store);
                services.AddSingleton<IVersionedEmbeddingRepository>(new PostgresVersionedEmbeddingRepository(_source, _tenant));
                services.AddSingleton<IEvaluationDatasetStore>(new LifecycleDataset());
                services.Configure<EmbeddingVersioningOptions>(o => { o.Enabled = true; o.RequiredStrategies = ["semantic"]; });
            }
        };
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/embedding-versions", VersionRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/embedding-versions", VersionRequest())).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/embedding-versions/v2/reindex", new { })).StatusCode);
        var job = (await store.ClaimAsync(Guid.NewGuid(), 180, CancellationToken.None))!;
        await Processor(store, new ProfileEmbeddings()).ProcessAsync(job, CancellationToken.None);
        var comparison = await client.PostAsJsonAsync("/api/evaluation/retrieval/compare-versions",
            new VersionComparisonRequest("v1", "v2", "fixture", ["semantic", "keyword", "hybrid"], 1));
        Assert.Equal(HttpStatusCode.OK, comparison.StatusCode);
        await using (var count = _source.CreateCommand("SELECT count(*) FROM embedding_version_evaluations WHERE passed"))
            Assert.Equal(6L, await count.ExecuteScalarAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/embedding-versions/v2/activate", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/embedding-versions/active")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/embedding-versions/v2/progress")).StatusCode);
        var ingestion = await client.PostAsJsonAsync("/api/semantic-search/documents",
            new IndexDocumentRequest("doc-new", "New title", "New content"));
        Assert.Equal(HttpStatusCode.Accepted, ingestion.StatusCode);
        Assert.Equal("Queued", (await store.ProgressAsync("v2", "tenant-a", CancellationToken.None))!.Status);
        await using (var original = _source.CreateCommand("SELECT embedding IS NULL FROM vector_documents WHERE id='doc-new'"))
            Assert.Equal(true, await original.ExecuteScalarAsync());
        var incremental = (await store.ClaimAsync(Guid.NewGuid(), 180, CancellationToken.None))!;
        await Processor(store, new ProfileEmbeddings()).ProcessAsync(incremental, CancellationToken.None);
        Assert.Equal(2, (await new PostgresVersionedEmbeddingRepository(_source, _tenant).SearchAsync(
            await new EmbeddingVersionResolver(store).GetActiveAsync(), ProfileEmbeddings.Unit(256), 5, null, null, CancellationToken.None)).Count);
    }

    [PostgresFact]
    public async Task Lifecycle_ConcurrentActivationHasExactlyOneWinner()
    {
        var store = await Lifecycle();
        var v2 = await store.CreateAsync(VersionRequest(), CancellationToken.None);
        await Run(store, new ProfileEmbeddings());
        await Gate(store, v2.Id);
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("VECTOR_DATABASE_TEST_CONNECTION"))
        { SearchPath = _schema + ",public", MaxPoolSize = 4 };
        var builder = new NpgsqlDataSourceBuilder(settings.ConnectionString);
        builder.UseVector();
        await using var source = builder.Build();
        var concurrent = new PostgresEmbeddingVersionRepository(source);
        async Task<bool> Activate()
        {
            try { await concurrent.SwitchAsync("v2", "tenant-a", false, ["semantic"], CancellationToken.None); return true; }
            catch (EmbeddingVersionConflictException) { return false; }
        }
        var outcomes = await Task.WhenAll(Activate(), Activate());
        Assert.Single(outcomes, won => won);
        Assert.Equal(v2.Id, (await store.GetActiveAsync())!.Id);
    }

    [PostgresFact]
    public async Task Lifecycle_GateConfigurationChangesInvalidatePreviousEvidence()
    {
        var store = await Lifecycle();
        var v2 = await store.CreateAsync(VersionRequest(), CancellationToken.None);
        await Run(store, new ProfileEmbeddings());
        await Gate(store, v2.Id);
        var changed = new PostgresEmbeddingVersionRepository(_source, Options.Create(new RetrievalEvaluationOptions
        {
            QualityGates = new RetrievalQualityGates
            {
                MinimumRecall = .9,
                MinimumMrr = .75,
                MinimumNdcg = .8,
                MaximumP95LatencyMs = 500,
                MaximumNdcgRegression = .03
            }
        }));
        await Assert.ThrowsAsync<EmbeddingVersionConflictException>(() => changed.SwitchAsync("v2", "tenant-a", false, ["semantic"], CancellationToken.None));
        await Gate(changed, v2.Id);
        await changed.SwitchAsync("v2", "tenant-a", false, ["semantic"], CancellationToken.None);
    }

    private sealed class LifecycleDataset : IEvaluationDatasetStore
    {
        public Task<EvaluationDataset> LoadDatasetAsync(string id, CancellationToken token) => Task.FromResult(
            new EvaluationDataset("fixture", "1", [new("q1", "payment", [new("doc-001", 3)])]));
        public Task<EvaluationBaseline> LoadBaselineAsync(string id, CancellationToken token) => throw new NotSupportedException();
    }

    private sealed class ProfileEmbeddings : IEmbeddingService
    {
        private int _calls;
        public int Calls => _calls;
        public Func<string, Task>? Before { get; set; }
        public static float[] Unit(int dimensions) { var v = new float[dimensions]; v[0] = 1; return v; }
        public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default)
            => EmbedAsync(text, new(Guid.Empty, "v1", "amazon.titan-embed-text-v2:0", 1024, true), cancellationToken);
        public async Task<EmbeddingResult> EmbedAsync(string text, EmbeddingProfile profile, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            if (Before is not null) await Before(text);
            return new(profile.ModelId, Unit(profile.Dimensions), 1, 1);
        }
    }
}

public sealed class EmbeddingManagementEndpointTests
{
    [Fact]
    public async Task Management_IsHiddenOutsideDevelopmentAndDisabledUntilConfigured()
    {
        await using var production = new ApiFactory { EnvironmentName = "Production" };
        using var client = production.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/embedding-versions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/embedding-versions/v2/activate", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/evaluation/retrieval/compare-versions", new { })).StatusCode);
        await using var development = new ApiFactory();
        using var dev = development.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await dev.GetAsync("/api/embedding-versions")).StatusCode);
    }
}
