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
