using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

// Uses the existing real PostgreSQL isolated-schema fixture; no in-memory FTS substitute.
public sealed partial class PostgresVectorSearchTests
{
    private PostgresKeywordRetriever Keywords() => new(_source, _tenant, Options.Create(new KeywordSearchOptions()));

    private Task<IReadOnlyList<KeywordSearchHit>> Lexical(string query, int topK = 100, MetadataFilter? filters = null, CancellationToken token = default)
        => Keywords().SearchAsync(new KeywordRetrievalRequest(query, topK, filters, DocumentIdentifiers.ExactCode(query)), token);

    private async Task PutText(string id, string content, DocumentMetadata? metadata = null)
        => await Store().UpsertAsync(new VectorDocument(id, id, content, Vector(1, 0), _tenant.TenantId,
            DocumentIdentifiers.Enrich(metadata, content)), CancellationToken.None);

    [PostgresFact]
    public async Task KeywordSearch_ImplementsEnglishWebsearchSyntaxAndStemming()
    {
        await PutText("a", "payment timeout gateway");
        await PutText("b", "payment success gateway");
        await PutText("c", "database timeout connection");
        await PutText("d", "deploying containers safely");
        await PutText("exception", "NullReferenceException in request processing");
        Assert.Equal(new[] { "a", "b" }, (await Lexical("payment")).Select(hit => hit.Id));
        Assert.Equal("a", Assert.Single(await Lexical("payment timeout")).Id); // AND by default
        Assert.Equal(3, (await Lexical("payment OR database")).Count);
        Assert.Equal("a", Assert.Single(await Lexical("\"payment timeout\"")).Id);
        Assert.Equal("b", Assert.Single(await Lexical("payment -timeout")).Id);
        Assert.Equal("d", Assert.Single(await Lexical("deploy")).Id);
        Assert.Equal("exception", Assert.Single(await Lexical("NullReferenceException")).Id);
        Assert.Empty(await Lexical("the and of"));
        Assert.Empty(await Lexical("zzzznomatchingdocument"));
        await PutText("a", "Kafka processing lag");
        Assert.DoesNotContain(await Lexical("payment"), hit => hit.Id == "a");
        Assert.Equal("a", Assert.Single(await Lexical("Kafka")).Id);
    }

    [PostgresFact]
    public async Task KeywordSearch_AppliesMetadataAndTenantBeforeLimit()
    {
        await PutText("high", "payment payment payment timeout", new DocumentMetadata(Service: "other", Environment: "production"));
        await PutText("matching", "payment timeout", new DocumentMetadata(Service: "payment-service", Environment: "production", Team: "Payments", Tags: ["critical", "gateway"]));
        await PutText("staging", "payment timeout", new DocumentMetadata(Service: "payment-service", Environment: "staging"));
        var filter = new MetadataFilter(Service: "payment-service", Environment: "production", Team: "Payments", Tags: ["gateway", "critical"]);
        Assert.Equal("matching", Assert.Single(await Lexical("payment", 1, filter)).Id);
        Assert.Empty(await Lexical("payment", 5, new MetadataFilter(Tags: ["missing"])));
        _tenant.TenantId = "tenant-b";
        Assert.Empty(await Lexical("payment"));
        await PutText("b-owned", "payment timeout", new DocumentMetadata(Service: "payment-service"));
        Assert.Equal("b-owned", Assert.Single(await Lexical("payment")).Id);
        _tenant.TenantId = "tenant-a";
        Assert.DoesNotContain(await Lexical("payment"), result => result.Id == "b-owned");
    }

    [PostgresFact]
    public async Task KeywordSearch_MatchesExactIdentifiersSeparatelyAndPreservesDeterministicRanking()
    {
        await PutText("code-042", "payment E-PAY-042 timeout", new DocumentMetadata(Source: "kb://code-042"));
        await PutText("code-043", "payment E-PAY-043 timeout");
        Assert.Equal("code-042", Assert.Single(await Lexical("e-pay-042")).Id);
        Assert.Equal("code-043", Assert.Single(await Lexical("E-PAY-043")).Id);
        await PutText("auth", "authentication HTTP 401 failure");
        Assert.Equal("auth", Assert.Single(await Lexical("HTTP 401")).Id);
        await PutText("z", "identical lexical ranking");
        await PutText("a", "identical lexical ranking");
        var ties = await Lexical("identical");
        Assert.Equal(new[] { "a", "z" }, ties.Select(hit => hit.Id));
        Assert.Equal(ties[0].LexicalScore, ties[1].LexicalScore);
        Assert.Equal("a", Assert.Single(await Lexical("identical", 1)).Id);
        var ranked = await Lexical("payment");
        Assert.Equal(ranked.OrderByDescending(hit => hit.LexicalScore).Select(hit => hit.LexicalScore), ranked.Select(hit => hit.LexicalScore));
    }

    [PostgresFact]
    public async Task KeywordSearch_UsesBoundParametersAndSupportsDatabaseCancellation()
    {
        await PutText("a", "payment timeout");
        Assert.Empty(await Lexical("'; DROP TABLE vector_documents; --"));
        Assert.Empty(await Lexical("payment", 5, new MetadataFilter(Service: "' OR '1'='1")));
        Assert.Equal(1, await Store().CountAsync(CancellationToken.None));
        await using var blocker = await _admin.OpenConnectionAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await using (var locking = new NpgsqlCommand($"LOCK TABLE \"{_schema}\".vector_documents IN ACCESS EXCLUSIVE MODE", blocker, transaction))
            await locking.ExecuteNonQueryAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Lexical("payment", token: cancellation.Token));
        await transaction.RollbackAsync();
        Assert.Single(await Lexical("payment"));
    }

    private ApiFactory KeywordApi(Action<IServiceCollection>? configure = null, NpgsqlDataSource? source = null) => new()
    {
        ConfigureTestServices = services =>
        {
            services.RemoveAll<NpgsqlDataSource>();
            services.AddSingleton(source ?? _source);
            services.RemoveAll<IVectorStore>();
            services.AddScoped<IVectorStore, PostgresVectorStore>();
            services.RemoveAll<ITenantContext>();
            services.AddSingleton<ITenantContext>(_tenant);
            configure?.Invoke(services);
        }
    };

    [PostgresFact]
    public async Task KeywordApi_SeedUsesExistingIngestionAndNeverEmbedsDuringRetrieval()
    {
        await using var factory = KeywordApi();
        using var client = factory.CreateClient();
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EngineeringIntelligence.slnx"))) directory = directory.Parent;
        var documents = JsonSerializer.Deserialize<IndexDocumentRequest[]>(await File.ReadAllTextAsync(Path.Combine(directory!.FullName,
            "database", "seeds", "section-3.7-documents.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        foreach (var document in documents)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/semantic-search/documents", document)).StatusCode);
        Assert.Equal(documents.Length, factory.Embeddings.Calls);
        var response = await client.PostAsJsonAsync("/api/search/keyword", new { query = "E-PAY-042", topK = 5, filters = new { service = "payment-service", environment = "production" } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("keyword", json.GetProperty("searchType").GetString());
        Assert.Equal("exact_identifier", json.GetProperty("matchType").GetString());
        var hit = Assert.Single(json.GetProperty("results").EnumerateArray());
        Assert.Equal("section37-payment-timeout-042", hit.GetProperty("documentId").GetString());
        Assert.Equal(hit.GetProperty("documentId").GetString(), hit.GetProperty("chunkId").GetString());
        Assert.Equal(1, hit.GetProperty("rank").GetInt32());
        Assert.True(hit.TryGetProperty("lexicalScore", out _));
        Assert.True(hit.TryGetProperty("source", out _));
        Assert.False(hit.TryGetProperty("cosineSimilarity", out _));
        Assert.Equal(documents.Length, factory.Embeddings.Calls);
        Assert.Equal(0, factory.Model.Calls);
        Assert.Equal(documents.Length, await Store().CountAsync(CancellationToken.None));
        _tenant.TenantId = "tenant-b";
        var isolated = await client.PostAsJsonAsync("/api/search/keyword", new { query = "payment" });
        Assert.Equal(0, (await isolated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("resultCount").GetInt32());
        _tenant.TenantId = "tenant-a";
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/semantic-search/search", new { query = "payment timeout", filters = new { service = "payment-service" } })).StatusCode);
        Assert.Equal(documents.Length + 1, factory.Embeddings.Calls);
    }

    [PostgresFact]
    public async Task KeywordMigration_PreservesExistingRowsAndIndexesAndSupportsRollback()
    {
        await using (var drop = _source.CreateCommand("ALTER TABLE vector_documents DROP COLUMN search_vector")) await drop.ExecuteNonQueryAsync();
        await PutText("legacy", "payment timeout", new DocumentMetadata(Department: "Engineering"));
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EngineeringIntelligence.slnx"))) directory = directory.Parent;
        var migrations = Path.Combine(directory!.FullName, "database", "migrations");
        var up = (await File.ReadAllTextAsync(Path.Combine(migrations, "005-keyword-search.up.sql"))).Replace("public.", $"\"{_schema}\".", StringComparison.Ordinal);
        var down = (await File.ReadAllTextAsync(Path.Combine(migrations, "005-keyword-search.down.sql"))).Replace("public.", $"\"{_schema}\".", StringComparison.Ordinal);
        await using (var apply = _source.CreateCommand(up)) await apply.ExecuteNonQueryAsync();
        await using (var repeat = _source.CreateCommand(up)) await repeat.ExecuteNonQueryAsync();
        Assert.Equal("legacy", Assert.Single(await Lexical("payment")).Id);
        await using (var rollback = _source.CreateCommand(down)) await rollback.ExecuteNonQueryAsync();
        await using var check = _source.CreateCommand($"SELECT content,metadata::text,embedding,to_regclass('{_schema}.test_vector_hnsw') IS NOT NULL FROM vector_documents");
        await using var reader = await check.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("payment timeout", reader.GetString(0));
        Assert.Contains("Engineering", reader.GetString(1));
        Assert.Equal(Vector(1, 0), reader.GetFieldValue<Pgvector.Vector>(2).ToArray());
        Assert.True(reader.GetBoolean(3));
    }
}
