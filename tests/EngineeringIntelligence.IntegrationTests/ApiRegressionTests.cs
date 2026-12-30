using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class ApiRegressionTests
{
    [Theory]
    [InlineData("Single", 1)]
    [InlineData("Chained", 2)]
    [InlineData("Parallel", 4)]
    public async Task EngineeringAnalysis_PreservesContractAndCallCounts(string mode, int calls)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/engineering/analyse", new { transcript = "meeting", mode });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(mode, json.GetProperty("mode").GetString());
        Assert.Equal(calls, json.GetProperty("modelCalls").GetInt32());
        Assert.Equal(calls, factory.Model.Calls);
        Assert.Equal("answer", json.GetProperty("report").GetString());
    }

    [Theory]
    [InlineData("/api/ai/chat", "{\"prompt\":\"\"}")]
    [InlineData("/api/engineering/analyse", "{\"transcript\":\"\"}")]
    [InlineData("/api/engineering/analyse", "{\"transcript\":\"meeting\",\"mode\":99}")]
    [InlineData("/api/meetings/summarise", "{\"transcript\":\"meeting\",\"promptVersion\":\"v9\"}")]
    [InlineData("/api/meetings/summarise/structured", "{\"transcript\":\"\"}")]
    [InlineData("/api/ai/chat/tools", "{\"message\":\"\"}")]
    [InlineData("/api/ai/chat/cached", "{\"prompt\":\"\"}")]
    [InlineData("/api/ai/chat/routed", "{\"message\":\"\"}")]
    [InlineData("/api/ai/jobs", "{\"message\":\"\"}")]
    public async Task Validation_PreservesBadRequestWithoutCallingProvider(string route, string body)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync(route, content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData("/api/ai/chat", "{}", "Prompt is required.")]
    [InlineData("/api/ai/chat", "{\"prompt\":null}", "Prompt is required.")]
    [InlineData("/api/meetings/summarise", "{}", "Meeting transcript is required.")]
    [InlineData("/api/ai/chat/tools", "{}", "Message is required.")]
    public async Task MissingFields_PreserveLegacyValidationEnvelope(string route, string body, string error)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync(route, content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData("{", "application/json", 400)]
    [InlineData("null", "application/json", 400)]
    [InlineData("{\"prompt\":3}", "application/json", 400)]
    [InlineData("hello", "text/plain", 415)]
    [InlineData("{\"prompt\":\"hello\"}", "text/json", 415)]
    public async Task BindingErrors_PreserveProductionStatusAndEmptyBody(string body, string mediaType, int status)
    {
        await using var factory = new ApiFactory { EnvironmentName = "Production" };
        using var client = factory.CreateClient();
        using var content = new StringContent(body, System.Text.Encoding.UTF8, mediaType);
        var response = await client.PostAsync("/api/ai/chat", content);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, factory.Model.Calls);
    }

    [Fact]
    public async Task Chat_PreservesJsonAndCorrelationHeader()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "regression-test");
        var response = await client.PostAsJsonAsync("/api/ai/chat", new { prompt = "Hello" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("regression-test", Assert.Single(response.Headers.GetValues("X-Correlation-ID")));
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("answer", json.GetProperty("response").GetString());
        Assert.Equal("apac.amazon.nova-micro-v1:0", json.GetProperty("modelId").GetString());
        Assert.Equal(2, json.GetProperty("totalTokens").GetInt32());
        Assert.Equal("end_turn", json.GetProperty("stopReason").GetString());
    }

    [Fact]
    public async Task StreamingAndCache_PreserveSseAndCacheContract()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var stream = await client.PostAsJsonAsync("/api/ai/chat/stream", new { prompt = "Hello" });
        Assert.Equal("text/event-stream", stream.Content.Headers.ContentType!.MediaType);
        var text = await stream.Content.ReadAsStringAsync();
        Assert.Contains("event: delta", text);
        Assert.Contains("event: usage", text);
        Assert.Contains("event: completed", text);
        var first = await client.PostAsJsonAsync("/api/ai/chat/cached", new { prompt = "Cached hello" });
        var second = await client.PostAsJsonAsync("/api/ai/chat/cached", new { prompt = "Cached hello" });
        Assert.False((await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("cached").GetBoolean());
        Assert.True((await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("cached").GetBoolean());
        Assert.Equal(2, factory.Model.Calls);
    }

    [Fact]
    public async Task Conversations_PreserveHistoryIsolationAndDelete()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var created = await client.PostAsync("/api/ai/conversations", null);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("conversationId").GetGuid();
        var route = $"/api/ai/conversations/{id}";
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(route + "/messages", new { message = "I prefer C#" })).StatusCode);
        var history = await client.GetFromJsonAsync<JsonElement>(route);
        Assert.Equal(2, history.GetProperty("totalMessages").GetInt32());
        Assert.Equal("I prefer C#", history.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/ai/conversations/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(route)).StatusCode);
    }

    [Fact]
    public async Task Host_ResolvesAllFeaturesWithScopeValidationAndNoAwsCalls()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IEngineeringAnalysisWorkflow>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<StructuredMeetingService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IChatCacheService>());
        foreach (var route in new[] { "/api/ai/models", "/api/ai/usage/summary", "/api/ai/usage/records", "/api/ai/usage/pricing", "/api/debug/meeting-schema" })
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(route)).StatusCode);
        Assert.Equal(0, factory.Model.Calls);
    }

    [Fact]
    public void EndpointInventory_PreservesAllMethodsAndPaths()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .SelectMany(endpoint =>
                endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(method =>
                    $"{method} /{endpoint.RoutePattern.RawText!.Trim('/')}"))
            .Order().ToArray();
        string[] expected =
        [
            "GET /health",
            "POST /v1/embeddings",
            "POST /api/embeddings",
            "POST /api/embeddings/compare",
            "POST /v1/embeddings/compare",
            "POST /api/semantic-search/documents",
            "POST /api/semantic-search/search",
            "POST /api/search/keyword",
            "POST /api/search/hybrid",
            "POST /api/search/rerank",
            "POST /api/evaluation/retrieval/metrics",
            "POST /api/evaluation/retrieval/run",
            "POST /api/evaluation/retrieval/benchmark",
            "POST /api/evaluation/retrieval/benchmark-dataset",
            "POST /api/evaluation/retrieval/compare-versions",
            "GET /api/embedding-versions", "GET /api/embedding-versions/active", "POST /api/embedding-versions",
            "POST /api/semantic-cache/ask", "GET /api/semantic-cache/stats", "GET /api/semantic-cache/entries",
            "DELETE /api/semantic-cache/entries/{id:guid}", "DELETE /api/semantic-cache/entries", "POST /api/semantic-cache/evaluate",
            "POST /api/embedding-versions/{version}/reindex", "GET /api/embedding-versions/{version}/progress",
            "POST /api/embedding-versions/{version}/activate", "POST /api/embedding-versions/{version}/rollback",
            "POST /api/ai/chat", "POST /api/ai/chat/routed", "POST /api/ai/chat/tools",
            "POST /api/ai/chat/cached", "POST /api/ai/chat/stream",
            "POST /api/engineering/analyse", "POST /api/meetings/summarise", "POST /api/meetings/summarise/structured",
            "GET /api/ai/models", "POST /api/ai/routing/preview", "POST /api/ai/routing/simulate-fallback",
            "POST /api/ai/conversations", "GET /api/ai/conversations/{conversationId:guid}",
            "DELETE /api/ai/conversations/{conversationId:guid}", "POST /api/ai/conversations/{conversationId:guid}/messages",
            "POST /api/ai/jobs", "GET /api/ai/jobs/{jobId:guid}", "GET /api/ai/jobs/{jobId:guid}/result", "DELETE /api/ai/jobs/{jobId:guid}",
            "GET /api/ai/usage/summary", "GET /api/ai/usage/records", "GET /api/ai/usage/pricing",
            "GET /api/debug/meeting-schema", "GET /api/ai/limits/status", "POST /api/ai/limits/test",
            "POST /api/ai/limits/concurrency-test", "POST /api/ai/resilience/simulate/{scenario}"
        ];
        Assert.Equal(expected.Order(), endpoints);
    }

    [Theory]
    [InlineData("capacity", 429, "ai_capacity_exceeded")]
    [InlineData("budget", 429, "ai_budget_exceeded")]
    [InlineData("provider", 503, null)]
    public async Task Errors_PreserveEnvelopesWithoutExposingProviderPayloads(string failure, int status, string? error)
    {
        await using var factory = new ApiFactory();
        factory.Model.Failure = failure switch
        {
            "capacity" => new AiCapacityExceededException("private provider payload"),
            "budget" => new AiBudgetExceededException("daily", 1, 0, 1),
            _ => new AiProviderException(AiProviderFailure.Unavailable, new Exception("private provider payload"))
        };
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/ai/chat", new { prompt = "hello" });
        Assert.Equal(status, (int)response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private provider payload", body);
        using var json = JsonDocument.Parse(body);
        if (error is not null) Assert.Equal(error, json.RootElement.GetProperty("error").GetString());
        else Assert.Equal(status, json.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task RateLimit_Preserves429ResponseWithoutExtraProviderCall()
    {
        await using var factory = new ApiFactory { RequestsPerMinute = 1 };
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/ai/chat", new { prompt = "hello" })).StatusCode);
        var response = await client.PostAsJsonAsync("/api/ai/chat", new { prompt = "hello again" });
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("rate_limit_exceeded", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(1, factory.Model.Calls);
    }

    [Fact]
    public async Task Production_HidesDevelopmentDiagnostics()
    {
        await using var factory = new ApiFactory { EnvironmentName = "Production" };
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/ai/limits/status")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/debug/meeting-schema")).StatusCode);
    }

    internal sealed class ApiFactory : WebApplicationFactory<Program>
    {
        public FakeModel Model { get; } = new();
        public FakeEmbeddingService Embeddings { get; } = new();
        public TestTenantContext Tenant { get; } = new();
        public int RequestsPerMinute { get; init; } = 1000;
        public string EnvironmentName { get; init; } = "Development";
        public Action<IServiceCollection>? ConfigureTestServices { get; init; }
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(EnvironmentName);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["AiLimits:RequestsPerMinute"] = RequestsPerMinute.ToString(),
                    ["ModelRouting:SimulationMode"] = "true",
                    ["AiJobs:SimulatedDelaySeconds"] = "0"
                }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IModelInvoker>();
                services.AddSingleton<IModelInvoker>(Model);
                services.RemoveAll<IModelInvokerRegistry>();
                services.AddSingleton<IModelInvokerRegistry>(new FakeRegistry(Model));
                services.RemoveAll<IEmbeddingService>();
                services.AddSingleton<IEmbeddingService>(Embeddings);
                services.RemoveAll<IVectorStore>();
                services.RemoveAll<ITenantContext>();
                services.AddSingleton<ITenantContext>(Tenant);
                services.AddSingleton<IVectorStore, EngineeringIntelligence.Infrastructure.InMemoryVectorStore>();
                // Exporters are unnecessary for contract tests; the production host retains them.
                services.RemoveAll<IHostedService>();
                services.RemoveAll<ILoggerProvider>();
                ConfigureTestServices?.Invoke(services);
            });
        }
    }

    private sealed class FakeRegistry(IModelInvoker model) : IModelInvokerRegistry
    {
        public IModelInvoker GetInvoker(string modelName) => model;
    }

    internal sealed class FakeEmbeddingService : IEmbeddingService
    {
        private int _calls;
        public int Calls => _calls;
        public Func<string, CancellationToken, Task<EmbeddingResult>>? Operation { get; set; }
        public async Task<EmbeddingResult> EmbedAsync(string text, EmbeddingProfile profile, CancellationToken cancellationToken = default)
        {
            var result = await EmbedAsync(text, cancellationToken);
            if (result.Embedding.Length == profile.Dimensions) return result with { ModelId = profile.ModelId };
            var vector = new float[profile.Dimensions]; vector[0] = 1;
            return result with { ModelId = profile.ModelId, Embedding = vector };
        }
        public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _calls);
            if (Operation is not null) return Operation(text, cancellationToken);
            var vector = new float[1024];
            vector[0] = 1;
            return Task.FromResult(new EmbeddingResult("amazon.titan-embed-text-v2:0", vector, 3, 150));
        }
    }

    internal sealed class FakeModel : IModelInvoker
    {
        private int _calls;
        public int Calls => _calls;
        public Exception? Failure { get; set; }
        public string Output { get; set; } = "answer";
        public Func<CancellationToken, IAsyncEnumerable<ChatStreamEvent>>? Stream { get; set; }
        public Task<ModelResponse> InvokeAsync(ModelRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Failure is not null) throw Failure;
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new ModelResponse(new ModelOutput(new ModelMessage
            {
                Role = "assistant",
                Content = [new ModelContent { Text = Output }]
            }), new ModelUsage(1, 1, 2), "end_turn"));
        }
        public async IAsyncEnumerable<ChatStreamEvent> StreamAsync(ModelRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _calls);
            if (Stream is not null)
            {
                await foreach (var item in Stream(cancellationToken).WithCancellation(cancellationToken)) yield return item;
                yield break;
            }
            if (Failure is not null) throw Failure;
            yield return new ChatStreamEvent("delta", "answer");
            await Task.Yield();
            yield return new ChatStreamEvent("stop", StopReason: "end_turn");
            yield return new ChatStreamEvent("usage", InputTokens: 1, OutputTokens: 1);
            yield return new ChatStreamEvent("completed");
        }
    }
}
