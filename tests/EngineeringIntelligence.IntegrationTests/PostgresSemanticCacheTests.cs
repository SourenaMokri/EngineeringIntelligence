using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class PostgresSemanticCacheTests : IAsyncLifetime
{
    [CacheInfrastructureFact]
    public async Task Controller_RealRedisAndPostgresSupportMissHitPromotionAndAliasInvalidation()
    {
        var context = new HttpContext();
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<NpgsqlDataSource>(); services.AddSingleton(_source);
                services.RemoveAll<ICacheContextResolver>(); services.AddSingleton<ICacheContextResolver>(context);
                services.RemoveAll<ICacheIdentityContext>(); services.AddSingleton<ICacheIdentityContext>(context);
                services.Configure<SemanticCacheOptions>(o => { o.Enabled = true; o.RedisConnection = Environment.GetEnvironmentVariable("REDIS_CACHE_TEST_CONNECTION")!; });
            }
        };
        using var client = factory.CreateClient();
        async Task<JsonElement> Ask(string question)
        {
            var response = await client.PostAsJsonAsync("/api/semantic-cache/ask", new { question });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        var miss = await Ask("What is HTTP caching?");
        Assert.Equal("Miss", miss.GetProperty("cacheStatus").GetString());
        Assert.Equal("ExactHit", (await Ask("What is HTTP caching?")).GetProperty("cacheStatus").GetString());
        Assert.Equal("SemanticHit", (await Ask("Explain HTTP caching?")).GetProperty("cacheStatus").GetString());
        Assert.Equal("ExactHit", (await Ask("Explain HTTP caching?")).GetProperty("cacheStatus").GetString());
        var entries = await client.GetFromJsonAsync<JsonElement>("/api/semantic-cache/entries");
        Assert.Equal(1, entries.GetProperty("total").GetInt64());
        Assert.False(entries.GetProperty("entries")[0].TryGetProperty("embedding", out _));
        var id = miss.GetProperty("cacheEntryId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/semantic-cache/entries/{id}")).StatusCode);
        Assert.Equal("Miss", (await Ask("Explain HTTP caching?")).GetProperty("cacheStatus").GetString());
        Assert.Equal(2, factory.Model.Calls);
        Assert.Equal(3, factory.Embeddings.Calls);
    }
    private sealed class HttpContext : ICacheContextResolver, ICacheIdentityContext
    {
        public CacheIdentity Identity { get; } = new("http-cache-test", Guid.NewGuid().ToString(), "p1");
        private readonly EmbeddingProfile _embedding = new(Guid.NewGuid(), "v1", "amazon.titan-embed-text-v2:0", 256, true);
        public Task<CacheExecutionContext> ResolveAsync(CancellationToken token) => Task.FromResult(new CacheExecutionContext(
            Identity, "apac.amazon.nova-micro-v1:0", "Explain engineering concepts.", "prompt-v1", _embedding));
    }
    private readonly string _schema = "semantic_cache_tests_" + Guid.NewGuid().ToString("N");
    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _source = null!;
    private PostgresSemanticCacheRepository _store = null!;
    private readonly CacheScope _scope = new(new string('a', 64), new string('b', 64), 0);
    private readonly EmbeddingProfile _profile = new(Guid.NewGuid(), "v1", "amazon.titan-embed-text-v2:0", 256, true);
    public async Task InitializeAsync()
    {
        var connection = Environment.GetEnvironmentVariable("VECTOR_DATABASE_TEST_CONNECTION")!;
        _admin = NpgsqlDataSource.Create(connection);
        await using var create = _admin.CreateCommand($"CREATE SCHEMA \"{_schema}\""); await create.ExecuteNonQueryAsync();
        var settings = new NpgsqlConnectionStringBuilder(connection) { SearchPath = _schema + ",public", MaxPoolSize = 10 };
        var builder = new NpgsqlDataSourceBuilder(settings.ConnectionString); builder.UseVector(); _source = builder.Build();
        await using var context = new SemanticCacheDbContext(new DbContextOptionsBuilder<SemanticCacheDbContext>().UseNpgsql(_source, o => o.UseVector()).Options);
        await context.Database.MigrateAsync();
        _store = new(_source); await _store.GetGenerationAsync(_scope.OwnerHash, default);
    }
    public async Task DisposeAsync()
    {
        if (_source is not null) await _source.DisposeAsync();
        if (_admin is not null)
        {
            await using var drop = _admin.CreateCommand($"DROP SCHEMA IF EXISTS \"{_schema}\" CASCADE"); await drop.ExecuteNonQueryAsync(); await _admin.DisposeAsync();
        }
    }
    private CachedAnswer Answer(string question = "What is SQL indexing?") => new(Guid.NewGuid(), _scope.OwnerHash, _scope.ScopeHash, 0,
        question, new ContentHashService().CalculateHash(question), "An explanation.", _profile.VersionId.ToString(), 256,
        "generation", "prompt-v1", "v1", 10, 20, .001m, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(10));
    private static float[] Vector(int dimensions = 256) { var result = new float[dimensions]; result[0] = 1; return result; }
    [PostgresFact]
    public async Task Migration_UpsertSearchUsageAndPaginationWorkWithoutReturningVectors()
    {
        var answer = Answer();
        var saved = await _store.UpsertAsync(_scope, answer, Vector(), default);
        var hit = Assert.Single(await _store.SearchAsync(_scope, _profile, Vector(), 5, default));
        Assert.Equal(answer.Id, hit.Answer.Id); Assert.Equal(1, hit.Similarity, 6);
        await _store.TouchAsync(_scope, answer.Id, default);
        var page = await _store.ListAsync(_scope.OwnerHash, 1, 10, default);
        Assert.Equal(1, page.Total); Assert.Equal(1, page.Entries.Single().HitCount);
        Assert.Equal(1, (await _store.StatsAsync(_scope.OwnerHash, default)).Hits);
        var serialized = System.Text.Json.JsonSerializer.Serialize(page);
        Assert.DoesNotContain("\"Embedding\":", serialized);
        Assert.False((await _store.ListAsync(_scope.OwnerHash, 2, 10, default)).Entries.Any());
        Assert.Equal(1, (await _store.ListAsync(_scope.OwnerHash, 2, 10, default)).Total);
    }
    [PostgresFact]
    public async Task ConcurrentUpserts_ProduceOneStableEntry()
    {
        var a = Answer();
        var saved = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _store.UpsertAsync(_scope, a with { Id = Guid.NewGuid() }, Vector(), default)));
        Assert.Single(saved.Select(s => s!.Id).Distinct());
        Assert.Equal(1, (await _store.StatsAsync(_scope.OwnerHash, default)).Entries);
    }
    [PostgresFact]
    public async Task DimensionAndVersionFilters_PreventIncompatibleDistances()
    {
        await _store.UpsertAsync(_scope, Answer("Explain SQL indexing") with { Dimensions = 512, EmbeddingVersion = Guid.NewGuid().ToString() }, Vector(512), default);
        await _store.UpsertAsync(_scope, Answer(), Vector(), default);
        Assert.Single(await _store.SearchAsync(_scope, _profile, Vector(), 10, default));
        Assert.Empty(await _store.SearchAsync(_scope with { ScopeHash = new string('c', 64) }, _profile, Vector(), 10, default));
        Assert.Empty(await _store.SearchAsync(_scope with { OwnerHash = new string('d', 64) }, _profile, Vector(), 10, default));
    }
    [PostgresFact]
    public async Task ScopedDeletion_FencesOldWritesAndSearchesAndDeniesOtherOwners()
    {
        var answer = Answer(); await _store.UpsertAsync(_scope, answer, Vector(), default);
        Assert.False(await _store.DeleteAsync(new string('d', 64), answer.Id, default));
        Assert.True(await _store.DeleteAsync(_scope.OwnerHash, answer.Id, default));
        Assert.Equal(1, await _store.GetGenerationAsync(_scope.OwnerHash, default));
        Assert.Null(await _store.UpsertAsync(_scope, answer, Vector(), default));
        Assert.Empty(await _store.SearchAsync(_scope, _profile, Vector(), 10, default));
    }
    [PostgresFact]
    public async Task ExpiredEntries_AreExcludedAndBatchedCleanupIsBounded()
    {
        foreach (var q in new[] { "Explain SQL indexing", "Explain HTTP caching", "Explain Redis persistence" })
            await _store.UpsertAsync(_scope, Answer(q) with { CreatedAt = DateTimeOffset.UtcNow.AddDays(-2), ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1) }, Vector(), default);
        Assert.Empty(await _store.SearchAsync(_scope, _profile, Vector(), 10, default));
        Assert.Equal(2, await _store.CleanupAsync(2, default)); Assert.Equal(1, await _store.CleanupAsync(2, default));
    }
    [PostgresFact]
    public async Task ExactOnlyEntries_AreDurableButNeverVectorCandidates()
    {
        await _store.UpsertAsync(_scope, Answer() with { Dimensions = 0 }, null, default);
        Assert.Equal(1, (await _store.StatsAsync(_scope.OwnerHash, default)).Entries);
        Assert.Empty(await _store.SearchAsync(_scope, _profile, Vector(), 10, default));
    }
    [PostgresFact]
    public async Task Migration_HasNoPendingModelChangesAndCanRollBackOnlyItsOwnTables()
    {
        await using var context = new SemanticCacheDbContext(new DbContextOptionsBuilder<SemanticCacheDbContext>().UseNpgsql(_source, o => o.UseVector()).Options);
        Assert.False(context.Database.HasPendingModelChanges());
        await context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync("0");
        await using var command = _source.CreateCommand("SELECT to_regclass('semantic_cache_entries') IS NULL");
        Assert.True((bool)(await command.ExecuteScalarAsync())!);
        await context.Database.MigrateAsync();
    }
}
