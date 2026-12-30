using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class SemanticCacheEndpointTests
{
    [Fact]
    public async Task Evaluation_UsesTheCompleteDatasetOncePerUniqueQuestionAndReportsBothModes()
    {
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.Configure<SemanticCacheOptions>(o => o.Enabled = true);
                services.RemoveAll<ICacheContextResolver>();
                services.AddSingleton<ICacheContextResolver, EvaluationContext>();
            }
        };
        using var client = factory.CreateClient();
        var response = await client.PostAsync("/api/semantic-cache/evaluate", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = (await response.Content.ReadFromJsonAsync<SemanticCacheEvaluationReport>())!;
        var pairs = await new EngineeringIntelligence.Infrastructure.FileSemanticCacheEvaluationDataset().LoadAsync(default);
        Assert.Equal(60, report.Pairs); Assert.Equal(7, report.Thresholds.Count);
        Assert.Equal(pairs.SelectMany(p => new[] { p.Question, p.Candidate }).Distinct().Count(), factory.Embeddings.Calls);
        Assert.Equal(factory.Embeddings.Calls, report.EmbeddingCalls); Assert.Equal(0, factory.Model.Calls);
        Assert.All(report.Thresholds, threshold =>
        {
            Assert.Equal(20, threshold.SimilarityOnly.TruePositives);
            Assert.Equal(40, threshold.SimilarityOnly.FalsePositives);
            Assert.True(threshold.Validated.FalsePositives < threshold.SimilarityOnly.FalsePositives);
            Assert.Equal(60, threshold.Validated.TruePositives + threshold.Validated.TrueNegatives
                + threshold.Validated.FalsePositives + threshold.Validated.FalseNegatives);
        });
    }
    private sealed class EvaluationContext : ICacheContextResolver
    {
        public Task<CacheExecutionContext> ResolveAsync(CancellationToken token) => Task.FromResult(new CacheExecutionContext(
            new("evaluation-test", "evaluation-user", "p1"), "apac.amazon.nova-micro-v1:0", "Engineering knowledge", "v1",
            new(Guid.NewGuid(), "v1", "amazon.titan-embed-text-v2:0", 256, true)));
    }
    [Fact]
    public async Task Ask_DisabledCaching_StillUsesExistingGenerationAndExposesUsage()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/semantic-cache/ask", new { question = "Explain HTTP caching." });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Bypass", body.GetProperty("cacheStatus").GetString());
        Assert.True(body.GetProperty("bedrockGenerationCalled").GetBoolean());
        Assert.False(body.GetProperty("embeddingGenerationCalled").GetBoolean());
        Assert.Equal(1, body.GetProperty("usage").GetProperty("generationInputTokens").GetInt32());
        Assert.Equal(1, factory.Model.Calls);
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"question\":\"\"}")]
    [InlineData("{\"question\":null}")]
    [InlineData("{\"question\":\"Explain HTTP\",\"eligible\":true}")]
    [InlineData("{\"question\":\"Explain HTTP\",\"tenantId\":\"someone-else\"}")]
    [InlineData("{\"question\":\"Explain HTTP\",\"userId\":\"someone-else\"}")]
    public async Task InvalidOrUntrustedFields_AreRejectedWithoutCallingBedrock(string json)
    {
        await using var factory = new ApiFactory(); using var client = factory.CreateClient();
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/semantic-cache/ask", content)).StatusCode);
        Assert.Equal(0, factory.Model.Calls);
    }
    [Theory]
    [InlineData("GET", "stats")]
    [InlineData("GET", "entries")]
    [InlineData("DELETE", "entries")]
    [InlineData("DELETE", "entries/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "evaluate")]
    [InlineData("POST", "ask")]
    public async Task Production_HidesUnAuthenticatedCacheAndManagementRoutes(string method, string route)
    {
        await using var factory = new ApiFactory { EnvironmentName = "Production" };
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/semantic-cache/" + route);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(request)).StatusCode);
    }
    [Theory]
    [InlineData("entries?page=0")]
    [InlineData("entries?pageSize=101")]
    [InlineData("entries?pageSize=0")]
    public async Task Pagination_IsValidated(string route)
    {
        await using var factory = new ApiFactory(); using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/semantic-cache/" + route)).StatusCode);
    }
    [Fact]
    public async Task Evaluation_WhenDisabledDoesNotCallEmbeddings()
    {
        await using var factory = new ApiFactory(); using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsync("/api/semantic-cache/evaluate", null)).StatusCode);
        Assert.Equal(0, factory.Embeddings.Calls); Assert.Equal(0, factory.Model.Calls);
    }
    [Fact]
    public async Task EvaluationDataset_HasAtLeastFiftyLabelledPairsAndRequiredCategories()
    {
        var pairs = await new EngineeringIntelligence.Infrastructure.FileSemanticCacheEvaluationDataset().LoadAsync(default);
        Assert.True(pairs.Count >= 50); Assert.Contains(pairs, p => p.ExpectedMatch); Assert.Contains(pairs, p => !p.ExpectedMatch);
        foreach (var category in new[] { "paraphrase", "unrelated", "negation", "http-code", "framework-version", "opposite-operation", "environment" })
            Assert.Contains(pairs, p => p.Category == category);
    }
}
