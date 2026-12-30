using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class RetrievalEvaluationEndpointTests
{
    private static readonly EvaluationQuery[] Queries = [new("q1", "question", [new("a", 3), new("b", 1)])];

    private static ApiFactory Factory(FakeStrategy? fake = null) => new()
    {
        ConfigureTestServices = services =>
        {
            services.RemoveAll<IRetrievalStrategy>();
            foreach (var name in new[] { "semantic", "keyword", "hybrid", "reranked" })
                services.AddSingleton<IRetrievalStrategy>(fake is not null && name == "semantic" ? fake : new FakeStrategy(name));
        }
    };

    [Fact]
    public async Task Metrics_RunAndBenchmark_ReturnDeterministicReportsWithoutAwsCalls()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        var metrics = await client.PostAsJsonAsync("/api/evaluation/retrieval/metrics",
            new { topK = 2, retrievedDocumentIds = new[] { "a", "b" }, relevantDocuments = Queries[0].RelevantDocuments });
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        var run = await client.PostAsJsonAsync("/api/evaluation/retrieval/run", new EvaluationRequest("semantic", 2, Queries));
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var report = await run.Content.ReadFromJsonAsync<EvaluationReport>();
        Assert.Equal(1, report!.Summary.NdcgAtK);
        Assert.True(report.QualityGates!.Passed);
        var benchmark = await client.PostAsJsonAsync("/api/evaluation/retrieval/benchmark",
            new BenchmarkRequest(["keyword", "semantic", "hybrid", "reranked"], 2, Queries));
        Assert.Equal(HttpStatusCode.OK, benchmark.StatusCode);
        var reports = await benchmark.Content.ReadFromJsonAsync<EvaluationReport[]>();
        Assert.Equal(4, reports!.Length);
        Assert.All(reports, item => Assert.Equal(report.DatasetFingerprint, item.DatasetFingerprint));
        Assert.Equal(0, factory.Model.Calls);
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task NamedDataset_LoadsVersionWithoutExcludingExistingUntaggedDocuments()
    {
        var fake = new FakeStrategy("semantic");
        await using var factory = Factory(fake);
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/evaluation/retrieval/benchmark-dataset",
            new DatasetBenchmarkRequest("local-documents-v1", ["semantic"], 3));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = Assert.Single((await response.Content.ReadFromJsonAsync<EvaluationReport[]>())!);
        Assert.Equal("local-documents-v1", report.DatasetId);
        Assert.Equal("1.0.0", report.DatasetVersion);
        Assert.True(report.TotalQueries >= 10);
        Assert.Null(fake.Filters);
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Theory]
    [InlineData("../appsettings.json")]
    [InlineData("C:\\secrets.json")]
    [InlineData("missing")]
    public async Task DatasetIdentifiers_AreAllowlisted(string id)
    {
        var fake = new FakeStrategy("semantic");
        await using var factory = Factory(fake);
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/evaluation/retrieval/benchmark-dataset",
            new DatasetBenchmarkRequest(id, ["semantic"], 3));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, fake.Calls);
    }

    [Theory]
    [InlineData("metrics")]
    [InlineData("run")]
    [InlineData("benchmark")]
    [InlineData("benchmark-dataset")]
    public async Task AllEvaluationEndpoints_AreUnavailableOutsideDevelopment(string action)
    {
        await using var factory = new ApiFactory { EnvironmentName = "Production" };
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync($"/api/evaluation/retrieval/{action}", new { })).StatusCode);
    }

    [Fact]
    public async Task InvalidBenchmark_IsRejectedBeforeAnyRetrieval()
    {
        var fake = new FakeStrategy("semantic");
        await using var factory = Factory(fake);
        using var client = factory.CreateClient();
        foreach (var request in new[]
        {
            new BenchmarkRequest(["semantic"], 21, Queries),
            new BenchmarkRequest(["semantic", "unknown"], 2, Queries),
            new BenchmarkRequest(["semantic"], 2, []),
            new BenchmarkRequest(["semantic", "semantic", "semantic", "semantic", "semantic"], 2, Queries)
        })
            Assert.Equal(HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/evaluation/retrieval/benchmark", request)).StatusCode);
        Assert.Equal(0, fake.Calls);
    }

    [Theory]
    [InlineData("{\"topK\":1,\"retrievedDocumentIds\":[\"a\"],\"relevantDocuments\":[{\"documentId\":\"a\"}]}")]
    [InlineData("{\"topK\":1,\"retrievedDocumentIds\":[\"a\"],\"relevantDocuments\":[{\"relevance\":3}]}")]
    public async Task MissingGroundTruthFields_AreRejected(string body)
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsync("/api/evaluation/retrieval/metrics", content)).StatusCode);
    }

    [Fact]
    public async Task InfrastructureFailure_Returns503InsteadOfLowQualityMetrics()
    {
        await using var factory = Factory(new FakeStrategy("semantic") { Fail = true });
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/evaluation/retrieval/run", new EvaluationRequest("semantic", 2, Queries));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task BaselineComparisons_RequireIdenticalKAndDatasetFingerprint()
    {
        await using var factory = Factory();
        using var client = factory.CreateClient();
        var initial = await client.PostAsJsonAsync("/api/evaluation/retrieval/run", new EvaluationRequest("semantic", 2, Queries));
        var baseline = (await initial.Content.ReadFromJsonAsync<EvaluationReport>())!;
        var valid = await client.PostAsJsonAsync("/api/evaluation/retrieval/run",
            new EvaluationRequest("semantic", 2, Queries, Baseline: baseline));
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        var invalid = await client.PostAsJsonAsync("/api/evaluation/retrieval/run",
            new EvaluationRequest("semantic", 1, Queries, Baseline: baseline));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    private sealed class FakeStrategy(string name) : IRetrievalStrategy
    {
        public string Name => name;
        public bool Fail { get; init; }
        public int Calls { get; private set; }
        public MetadataFilter? Filters { get; private set; }
        public Task<IReadOnlyList<string>> SearchAsync(string query, int topK, CancellationToken cancellationToken)
            => SearchAsync(query, topK, null, cancellationToken);
        public Task<IReadOnlyList<string>> SearchAsync(string query, int topK, MetadataFilter? filters, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Filters = filters;
            Calls++;
            if (Fail) throw new RetrievalUnavailableException("test retrieval outage");
            return Task.FromResult<IReadOnlyList<string>>(["a", "b"]);
        }
    }
}
