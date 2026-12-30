using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pgvector;

namespace EngineeringIntelligence.IntegrationTests;

public sealed partial class PostgresVectorSearchTests
{
    [PostgresFact]
    public async Task HybridAndStandaloneKeyword_UseIdenticalFullTextMatchingForDatabaseQueries()
    {
        await PutText("doc-001", "Investigate exhausted database connection pools by checking connection disposal, long running transactions, active connections and maximum pool size. Ensure all database connections are disposed correctly using await using.");
        await PutText("doc-004", "Database queries may time out due to missing indexes, inefficient SQL queries, blocking transactions or excessive database workload. Review query execution plans and investigate slow queries.");
        await using var factory = KeywordApi();
        using var client = factory.CreateClient();
        foreach (var (query, expectedMatches) in new[] { ("database", 2), ("database timeout", 0), ("database time out", 1) })
        {
            var keyword = await client.PostAsJsonAsync("/api/search/keyword", new { query, topK = 5 });
            Assert.Equal(HttpStatusCode.OK, keyword.StatusCode);
            var keywordBody = await keyword.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(expectedMatches, keywordBody.GetProperty("resultCount").GetInt32());

            var hybrid = await client.PostAsJsonAsync("/api/search/hybrid", new { query, topK = 5, includeDiagnostics = true });
            Assert.Equal(HttpStatusCode.OK, hybrid.StatusCode);
            var body = await hybrid.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(expectedMatches, body.GetProperty("diagnostics").GetProperty("keywordCandidates").GetInt32());
            Assert.False(body.GetProperty("isPartial").GetBoolean());
            foreach (var hit in keywordBody.GetProperty("results").EnumerateArray())
            {
                var fused = Assert.Single(body.GetProperty("results").EnumerateArray(), result =>
                    result.GetProperty("chunkId").GetString() == hit.GetProperty("chunkId").GetString());
                Assert.Equal(hit.GetProperty("rank").GetInt32(), fused.GetProperty("diagnostics").GetProperty("keywordRank").GetInt32());
                Assert.True(fused.GetProperty("diagnostics").GetProperty("keywordContribution").GetDouble() > 0);
            }
        }
        Assert.Equal(3, factory.Embeddings.Calls); // Only the three hybrid requests embed a query.
    }

    [PostgresFact]
    public async Task HybridKeywordMatch_ChangesSemanticWinnerThroughReciprocalRankFusion()
    {
        var store = Store();
        await store.UpsertAsync(new VectorDocument("semantic-first", "semantic", "database connection recovery",
            Vector(1, 0), "tenant-a"), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("semantic-second", "related", "network troubleshooting",
            Vector(0.8f, 0.6f), "tenant-a"), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("keyword-winner", "keyword", "payment timeout",
            Vector(0, 1), "tenant-a"), CancellationToken.None);
        await using var factory = KeywordApi();
        using var client = factory.CreateClient();

        var semantic = await client.PostAsJsonAsync("/api/semantic-search/search", new { query = "payment timeout", topK = 1 });
        Assert.Equal(HttpStatusCode.OK, semantic.StatusCode);
        var semanticBody = await semantic.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("semantic-first", Assert.Single(semanticBody.GetProperty("results").EnumerateArray()).GetProperty("id").GetString());

        var hybrid = await client.PostAsJsonAsync("/api/search/hybrid", new { query = "payment timeout", topK = 1, includeDiagnostics = true });
        Assert.Equal(HttpStatusCode.OK, hybrid.StatusCode);
        var body = await hybrid.Content.ReadFromJsonAsync<JsonElement>();
        var result = Assert.Single(body.GetProperty("results").EnumerateArray());
        Assert.Equal("keyword-winner", result.GetProperty("chunkId").GetString());
        Assert.Equal(3, result.GetProperty("diagnostics").GetProperty("semanticRank").GetInt32());
        Assert.Equal(1, result.GetProperty("diagnostics").GetProperty("keywordRank").GetInt32());
        Assert.Equal(1d / 63 + 1d / 61, result.GetProperty("fusionScore").GetDouble(), 12);
        Assert.Equal(1, body.GetProperty("diagnostics").GetProperty("keywordCandidates").GetInt32());
        Assert.False(body.GetProperty("isPartial").GetBoolean());
        Assert.Equal(2, factory.Embeddings.Calls); // One semantic baseline and one hybrid request.
        Assert.Equal(0, factory.Model.Calls);
    }

    [PostgresFact]
    public async Task HybridWithoutKeywordMatches_ReturnsSemanticResultsWithoutReportingBranchFailure()
    {
        await PutText("semantic-only", "database recovery");
        await using var factory = KeywordApi();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/search/hybrid", new { query = "payment timeout", includeDiagnostics = true });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("isPartial").GetBoolean());
        Assert.Empty(body.GetProperty("failedRetrievers").EnumerateArray());
        Assert.Equal(0, body.GetProperty("diagnostics").GetProperty("keywordCandidates").GetInt32());
        var result = Assert.Single(body.GetProperty("results").EnumerateArray());
        Assert.Equal("semantic-only", result.GetProperty("chunkId").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("diagnostics").GetProperty("keywordRank").ValueKind);
        Assert.Equal(0d, result.GetProperty("diagnostics").GetProperty("keywordContribution").GetDouble());
        Assert.Equal(1, factory.Embeddings.Calls);
    }

    [PostgresFact]
    public async Task HybridEndpoint_FusesTenantFilteredResultsAndSupportsPartial503()
    {
        await PutText("visible", "payment timeout", new DocumentMetadata(Service: "payment-service"));
        await PutText("other-service", "payment timeout", new DocumentMetadata(Service: "other"));
        _tenant.TenantId = "tenant-b";
        await PutText("other-tenant", "payment timeout", new DocumentMetadata(Service: "payment-service"));
        _tenant.TenantId = "tenant-a";
        await using var factory = KeywordApi();
        using var client = factory.CreateClient();
        var request = new { query = "payment", topK = 20, filters = new { service = "payment-service" }, includeDiagnostics = true };
        var response = await client.PostAsJsonAsync("/api/search/hybrid", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("isPartial").GetBoolean());
        var hit = Assert.Single(body.GetProperty("results").EnumerateArray());
        Assert.Equal("visible", hit.GetProperty("chunkId").GetString());
        Assert.Equal("visible", hit.GetProperty("documentId").GetString());
        Assert.Equal(1d / 61 + 1d / 61, hit.GetProperty("fusionScore").GetDouble(), 12);
        Assert.Equal(80, body.GetProperty("diagnostics").GetProperty("candidateK").GetInt32());
        Assert.Equal(1, body.GetProperty("diagnostics").GetProperty("overlappingCandidates").GetInt32());
        Assert.Equal(1, factory.Embeddings.Calls);
        Assert.Equal(0, factory.Model.Calls);

        factory.Embeddings.Operation = (_, _) => throw new AiProviderException(AiProviderFailure.Unavailable, new Exception("sensitive details"));
        var partial = await client.PostAsJsonAsync("/api/search/hybrid", request);
        Assert.Equal(HttpStatusCode.OK, partial.StatusCode);
        var partialBody = await partial.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(partialBody.GetProperty("isPartial").GetBoolean());
        Assert.Equal("semantic", Assert.Single(partialBody.GetProperty("failedRetrievers").EnumerateArray()).GetString());
        Assert.DoesNotContain("sensitive details", partialBody.GetRawText());

        // init-only options are configured by replacing IOptions for this failure-policy test.
        await using var noPartialFactory = KeywordApi(services => services.AddSingleton<Microsoft.Extensions.Options.IOptions<HybridSearchOptions>>(
            Microsoft.Extensions.Options.Options.Create(new HybridSearchOptions { EnablePartialResults = false })));
        noPartialFactory.Embeddings.Operation = factory.Embeddings.Operation;
        using var strict = noPartialFactory.CreateClient();
        var unavailable = await strict.PostAsJsonAsync("/api/search/hybrid", request);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Contains("Search retrieval unavailable", await unavailable.Content.ReadAsStringAsync());

        factory.Embeddings.Operation = (_, _) => throw new AiProviderException(AiProviderFailure.AccessDenied, new Exception("denied"));
        Assert.Equal(HttpStatusCode.BadGateway, (await client.PostAsJsonAsync("/api/search/hybrid", request)).StatusCode);
    }

    [PostgresFact]
    public async Task HybridInternalDepth_IgnoresPublicLimitsButPreservesThem()
    {
        for (var i = 0; i < 60; i++) await PutText($"depth-{i:D2}", "payment timeout", new DocumentMetadata(Service: "payment-service"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store().SearchAsync(Vector(1, 0), 80, null, CancellationToken.None));
        Assert.Equal(60, (await Store().SearchCandidatesAsync(Vector(1, 0), 80, CancellationToken.None)).Count);
        await using var factory = KeywordApi(services =>
            services.PostConfigure<KeywordSearchOptions>(options => { options.MaxTopK = 5; options.DefaultTopK = 5; }));
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/search/hybrid", new { query = "payment", topK = 20, includeDiagnostics = true });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(20, body.GetProperty("results").GetArrayLength());
        Assert.Equal(60, body.GetProperty("diagnostics").GetProperty("semanticCandidates").GetInt32());
        Assert.Equal(60, body.GetProperty("diagnostics").GetProperty("keywordCandidates").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/search/keyword", new { query = "payment", topK = 6 })).StatusCode);
    }

    [PostgresFact]
    public async Task HybridBranches_UseIndependentConcurrentPostgresConnections()
    {
        await PutText("parallel", "payment timeout");
        var applicationName = "hybrid-test-" + Guid.NewGuid().ToString("N");
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("VECTOR_DATABASE_TEST_CONNECTION"))
        { SearchPath = _schema + ",public", MaxPoolSize = 4, ApplicationName = applicationName };
        var builder = new NpgsqlDataSourceBuilder(settings.ConnectionString);
        builder.UseVector();
        await using var source = builder.Build();
        await using var factory = KeywordApi(services => services.AddSingleton<Microsoft.Extensions.Options.IOptions<HybridSearchOptions>>(
            Microsoft.Extensions.Options.Options.Create(new HybridSearchOptions { BranchTimeoutSeconds = 30 })), source);
        using var client = factory.CreateClient();
        await using var blocker = await _admin.OpenConnectionAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await using (var locking = new NpgsqlCommand($"LOCK TABLE \"{_schema}\".vector_documents IN ACCESS EXCLUSIVE MODE", blocker, transaction))
            await locking.ExecuteNonQueryAsync();
        var request = client.PostAsJsonAsync("/api/search/hybrid", new { query = "payment", includeDiagnostics = true });
        long waiting = 0;
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (waiting < 2)
            {
                await using var inspect = _admin.CreateCommand("SELECT count(DISTINCT pid) FROM pg_stat_activity WHERE application_name=@name AND wait_event_type='Lock'");
                inspect.Parameters.AddWithValue("name", applicationName);
                waiting = (long)(await inspect.ExecuteScalarAsync(deadline.Token))!;
                if (waiting < 2) await Task.Delay(25, deadline.Token);
            }
        }
        finally { await transaction.RollbackAsync(); }
        Assert.True(waiting >= 2);
        Assert.Equal(HttpStatusCode.OK, (await request).StatusCode);
        Assert.Equal(1, factory.Embeddings.Calls);
    }
}
