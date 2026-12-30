using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class ControllerMigrationTests
{
    [Fact]
    public void AllBusinessRoutes_AreUniqueControllerActionsWithResolvableDependencies()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(x => !x.RoutePattern.RawText!.StartsWith("/openapi/", StringComparison.Ordinal)
                && x.RoutePattern.RawText is not ("/health/live" or "/health/ready")).ToArray();
        Assert.Equal(49, endpoints.Length);
        using var scope = factory.Services.CreateScope();
        foreach (var endpoint in endpoints)
        {
            var action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>();
            Assert.NotNull(action);
            Assert.True(typeof(ControllerBase).IsAssignableFrom(action.ControllerTypeInfo));
            Assert.NotNull(action.ControllerTypeInfo.GetCustomAttribute<ApiControllerAttribute>());
            Assert.NotNull(ActivatorUtilities.CreateInstance(scope.ServiceProvider, action.ControllerTypeInfo.AsType()));
        }
        var keys = endpoints.SelectMany(x => x.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
            .Select(method => $"{method} {x.RoutePattern.RawText}"));
        Assert.Equal(49, keys.Distinct().Count());
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData("api/ai/chat", true)]
    [InlineData("api/ai/chat/stream", true)]
    [InlineData("api/ai/chat/cached", true)]
    [InlineData("api/ai/chat/tools", true)]
    [InlineData("api/ai/chat/routed", true)]
    [InlineData("api/engineering/analyse", true)]
    [InlineData("api/meetings/summarise", true)]
    [InlineData("api/meetings/summarise/structured", true)]
    [InlineData("api/ai/jobs", true)]
    [InlineData("v1/embeddings", true)]
    [InlineData("api/embeddings", true)]
    [InlineData("api/embeddings/compare", true)]
    [InlineData("v1/embeddings/compare", true)]
    [InlineData("api/semantic-search/documents", true)]
    [InlineData("api/semantic-search/search", true)]
    [InlineData("api/search/keyword", true)]
    [InlineData("api/search/hybrid", true)]
    [InlineData("api/ai/routing/simulate-fallback", false)]
    [InlineData("api/ai/routing/preview", false)]
    public void RateLimitMetadata_PreservesPolicies(string path, bool limited)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var endpoint = Assert.Single(factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            x => x.RoutePattern.RawText!.Trim('/') == path && x.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("POST"));
        var policy = endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>();
        var disabled = endpoint.Metadata.GetMetadata<DisableRateLimitingAttribute>() is not null;
        Assert.Equal(limited, policy?.PolicyName == "ai-api" && !disabled);
    }

    [Fact]
    public async Task OpenApi_GeneratesAllActionsSchemasResponsesAndSseMediaType()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await response.Content.ReadFromJsonAsync<JsonElement>();
        var paths = document.GetProperty("paths");
        Assert.Equal(49, paths.EnumerateObject().Sum(x => x.Value.EnumerateObject().Count()));
        var chat = paths.GetProperty("/api/ai/chat").GetProperty("post");
        Assert.True(chat.GetProperty("requestBody").GetProperty("required").GetBoolean());
        Assert.True(chat.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        Assert.True(chat.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(chat.GetProperty("responses").TryGetProperty("400", out _));
        Assert.True(chat.GetProperty("responses").TryGetProperty("429", out _));
        Assert.True(chat.GetProperty("responses").TryGetProperty("503", out _));
        Assert.True(chat.GetProperty("responses").TryGetProperty("504", out _));
        Assert.Equal(new[] { "application/json" }, chat.GetProperty("responses").GetProperty("200")
            .GetProperty("content").EnumerateObject().Select(x => x.Name));
        var stream = paths.GetProperty("/api/ai/chat/stream").GetProperty("post");
        Assert.True(stream.GetProperty("responses").GetProperty("200").GetProperty("content").TryGetProperty("text/event-stream", out _));
        var schemas = document.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.TryGetProperty("ChatResponse", out _));
        Assert.True(schemas.GetProperty("EngineeringAnalysisRequest").GetProperty("properties").TryGetProperty("mode", out _));
        Assert.True(schemas.GetProperty("AnalysisMode").TryGetProperty("enum", out var modes));
        Assert.Equal(new[] { "Single", "Chained", "Parallel" }, modes.EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(0, factory.Model.Calls);
    }

    [Fact]
    public async Task Production_ExcludesAllDiagnosticActionsAndDocumentation()
    {
        await using var factory = new ApiFactory { EnvironmentName = "Production" };
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToArray();
        Assert.Equal(31, endpoints.Count(x => x.Metadata.GetMetadata<ControllerActionDescriptor>() is not null));
        Assert.Equal(33, endpoints.Length);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/ai/routing/simulate-fallback", new { message = "hello" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/ai/resilience/simulate/success", null)).StatusCode);
    }

    [Fact]
    public async Task ToolsAndStructuredOutput_PreserveTypedResponsesAndRepairErrors()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tools = await client.PostAsJsonAsync("/api/ai/chat/tools", new { message = "general engineering question" });
        Assert.Equal(HttpStatusCode.OK, tools.StatusCode);
        Assert.Equal("answer", (await tools.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("answer").GetString());
        factory.Model.Output = """{"summary":"A meeting.","decisions":[],"actionItems":[],"risks":[]}""";
        var structured = await client.PostAsJsonAsync("/api/meetings/summarise/structured", new { transcript = "meeting" });
        Assert.Equal(HttpStatusCode.OK, structured.StatusCode);
        Assert.False((await structured.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repairAttempted").GetBoolean());
        factory.Model.Output = "invalid";
        var invalid = await client.PostAsJsonAsync("/api/meetings/summarise/structured", new { transcript = "meeting" });
        Assert.Equal(HttpStatusCode.BadGateway, invalid.StatusCode);
        var error = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Invalid model output", error.GetProperty("title").GetString());
        Assert.Equal("The model returned an invalid JSON contract.", error.GetProperty("detail").GetString());
        Assert.Equal(4, factory.Model.Calls);
    }

    [Fact]
    public async Task Routing_PreservesStrategyBindingPreviewAndSimulatedFallback()
    {
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services => services.PostConfigure<ModelRoutingOptions>(options => options.Models.Add(
                new ModelDefinition { Name = "fallback", ModelId = "fake-fallback", Enabled = true, QualityTier = 1, CostRank = 2, LatencyRank = 2 }))
        };
        using var client = factory.CreateClient();
        var input = new { message = "hello", strategy = "LowestCost", allowFallback = true };
        var preview = await client.PostAsJsonAsync("/api/ai/routing/preview", input);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal("LowestCost", (await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("strategy").GetString());
        var fallback = await client.PostAsJsonAsync("/api/ai/routing/simulate-fallback", input);
        Assert.Equal(HttpStatusCode.OK, fallback.StatusCode);
        var result = await fallback.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(result.GetProperty("fallbackUsed").GetBoolean());
        Assert.Equal("fallback", result.GetProperty("executedModel").GetString());
        Assert.Equal(0, factory.Model.Calls);
    }

    [Fact]
    public async Task Jobs_PreserveAcceptedLocationPollingResultsAndCancellationContracts()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var accepted = await client.PostAsJsonAsync("/api/ai/jobs", new { message = "hello" });
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var submitted = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        var id = submitted.GetProperty("jobId").GetGuid();
        var path = $"/api/ai/jobs/{id}";
        Assert.Equal(path, accepted.Headers.Location!.OriginalString);
        Assert.Equal(path, submitted.GetProperty("statusUrl").GetString());
        Assert.Equal("Queued", (await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("status").GetString());
        var pending = await client.GetAsync(path + "/result");
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        Assert.Equal(path, pending.Headers.Location!.OriginalString);
        var job = factory.Services.GetRequiredService<IAiJobStore>().Get(id)!;
        Assert.True(job.TryStart());
        job.Complete(new RoutedChatResponse("answer", "nova-micro", "nova-micro", RequestComplexity.Low,
            RoutingStrategy.Balanced, false, "reason", 1, true));
        var completed = await client.GetAsync(path + "/result");
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal("answer", (await completed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetProperty("answer").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync(path)).StatusCode);
        var another = await client.PostAsJsonAsync("/api/ai/jobs", new { message = "cancel me" });
        var cancelPath = another.Headers.Location!.OriginalString;
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync(cancelPath)).StatusCode);
        var cancelled = await client.GetAsync(cancelPath + "/result");
        Assert.Equal(HttpStatusCode.Conflict, cancelled.StatusCode);
        Assert.Equal("Job was cancelled.", (await cancelled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(0, factory.Model.Calls);
    }

    [Fact]
    public async Task Usage_PreservesOptionalQueryBindingFilteringAndLimits()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var ledger = factory.Services.GetRequiredService<AiUsageLedger>();
        var model = factory.Services.GetRequiredService<IOptions<AiCostOptions>>().Value.Models[0].ModelId;
        ledger.Complete(ledger.Reserve(model, 1, simulated: true), 1, 1);
        ledger.Complete(ledger.Reserve(model, 1, simulated: true), 2, 1);
        ledger.Complete(ledger.Reserve(model, 1), 3, 1);
        var records = await client.GetFromJsonAsync<JsonElement>("/api/ai/usage/records?simulated=true&limit=1");
        Assert.Equal(1, records.GetArrayLength());
        Assert.True(records[0].GetProperty("simulated").GetBoolean());
        var summary = await client.GetFromJsonAsync<JsonElement>("/api/ai/usage/summary?simulated=true");
        Assert.True(summary.GetProperty("simulated").GetBoolean());
        Assert.Equal(2, summary.GetProperty("daily").GetProperty("completedCount").GetInt32());
        var real = await client.GetFromJsonAsync<JsonElement>("/api/ai/usage/records");
        Assert.Equal(1, real.GetArrayLength());
        Assert.False(real[0].GetProperty("simulated").GetBoolean());
        var invalid = await client.GetAsync("/api/ai/usage/records?limit=not-an-integer");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("", await invalid.Content.ReadAsStringAsync());
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData("text/json")]
    [InlineData("application/vnd.engineering+json")]
    public async Task JsonResponses_PreserveContentTypeRegardlessOfAcceptHeader(string accept)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Accept.ParseAdd(accept);
        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("Healthy", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
        var invalid = await client.PostAsJsonAsync("/api/ai/chat", new { prompt = "" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("application/json", invalid.Content.Headers.ContentType!.MediaType);
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData("/api/ai/usage/records?simulated=")]
    [InlineData("/api/ai/usage/records?limit=")]
    [InlineData("/api/ai/usage/records?limit=%20")]
    [InlineData("/api/ai/usage/records?limit=1&limit=2")]
    [InlineData("/api/ai/usage/records?limit=1.0")]
    [InlineData("/api/ai/usage/records?simulated=1")]
    [InlineData("/api/ai/usage/summary?simulated=true&simulated=false")]
    public async Task EmptyRepeatedOrInvalidQueryValues_PreserveLegacy400(string path)
    {
        await using var factory = new ApiFactory { EnvironmentName = "Production" };
        using var client = factory.CreateClient();
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v2")]
    public async Task Meetings_PreservePromptVersionAndResponseContracts(string version)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/meetings/summarise", new { transcript = "meeting", promptVersion = version });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(version, body.GetProperty("promptVersion").GetString());
        Assert.Equal("answer", body.GetProperty("summary").GetString());
        Assert.Equal(1, factory.Model.Calls);
    }

    [Fact]
    public async Task Stream_DeliversAndFlushesFirstEventBeforeModelCompletes()
    {
        await using var factory = new ApiFactory();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Model.Stream = Events;
        async IAsyncEnumerable<ChatStreamEvent> Events([EnumeratorCancellation] CancellationToken ct)
        {
            yield return new ChatStreamEvent("delta", "first");
            await release.Task.WaitAsync(ct);
            yield return new ChatStreamEvent("completed");
        }
        using var client = factory.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ai/chat/stream") { Content = JsonContent.Create(new { prompt = "hello" }) };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        try
        {
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
            Assert.Equal("no", Assert.Single(response.Headers.GetValues("X-Accel-Buffering")));
            Assert.True(response.Headers.CacheControl!.NoCache);
            await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var reader = new StreamReader(body);
            Assert.Equal("event: delta", await reader.ReadLineAsync(timeout.Token));
            Assert.False(release.Task.IsCompleted);
            release.SetResult();
            Assert.Contains("event: completed", await reader.ReadToEndAsync(timeout.Token));
        }
        finally { release.TrySetResult(); }
        Assert.Equal(1, factory.Model.Calls);
    }

    [Fact]
    public async Task Stream_CallerCancellationReachesProvider()
    {
        await using var factory = new ApiFactory();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Model.Stream = Events;
        async IAsyncEnumerable<ChatStreamEvent> Events([EnumeratorCancellation] CancellationToken ct)
        {
            try
            {
                yield return new ChatStreamEvent("delta", "first");
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            finally { if (ct.IsCancellationRequested) cancelled.TrySetResult(); }
        }
        using var client = factory.CreateClient();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ai/chat/stream") { Content = JsonContent.Create(new { prompt = "hello" }) };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation.Token);
        await using var body = await response.Content.ReadAsStreamAsync();
        // After headers, closing the response body represents a disconnected SSE client.
        cancellation.Cancel();
        response.Dispose();
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, factory.Model.Calls);
    }

    [Fact]
    public async Task Stream_FailureAfterDeliveryKeeps200AndEmitsLegacyErrorFrame()
    {
        await using var factory = new ApiFactory();
        factory.Model.Stream = Events;
        static async IAsyncEnumerable<ChatStreamEvent> Events([EnumeratorCancellation] CancellationToken ct)
        {
            yield return new ChatStreamEvent("delta", "first");
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            throw new AiProviderException(AiProviderFailure.Unavailable, new Exception("private payload"));
        }
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/ai/chat/stream", new { prompt = "hello" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("event: delta", body);
        Assert.Contains("event: error\ndata: {\"error\":\"Streaming interrupted.\"}\n\n", body);
        Assert.DoesNotContain("private payload", body);
        Assert.Equal(1, factory.Model.Calls);
    }

    [Theory]
    [InlineData("capacity", 429, "ai_capacity_exceeded")]
    [InlineData("provider", 502, "Bedrock streaming failed.")]
    [InlineData("timeout", 502, "Bedrock streaming failed.")]
    public async Task Stream_FailureBeforeDeliveryPreservesStatusAndJsonError(string failure, int status, string error)
    {
        await using var factory = new ApiFactory();
        factory.Model.Failure = failure switch
        {
            "capacity" => new AiCapacityExceededException("private payload"),
            "timeout" => new TimeoutException("private payload"),
            _ => new AiProviderException(AiProviderFailure.Unavailable, new Exception("private payload"))
        };
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/ai/chat/stream", new { prompt = "hello" });
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(error, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(1, factory.Model.Calls);
    }
}
