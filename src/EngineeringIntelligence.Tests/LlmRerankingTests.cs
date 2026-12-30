using System.Text.Json;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Api.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class LlmRerankingTests
{
    private static readonly RerankCandidate[] Candidates =
    [new("first", "database", 0.9, 2), new("second", "timeout", 0.4, 1)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Service_EmitsRerankingTraceAndMetrics(bool fallback)
    {
        using var parent = new Activity("reranking-test").Start();
        Activity? stopped = null;
        using var traces = new ActivityListener
        {
            ShouldListenTo = source => source.Name == RetrievalTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == parent.TraceId) stopped = activity;
            }
        };
        ActivitySource.AddActivityListener(traces);
        var counters = new List<(string Name, long Value, string? Reranker)>();
        var durations = new List<(double Value, string? Reranker)>();
        using var metrics = new MeterListener();
        metrics.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == RetrievalTelemetry.SourceName)
                listener.EnableMeasurementEvents(instrument);
        };
        metrics.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (Activity.Current?.TraceId != parent.TraceId) return;
            counters.Add((instrument.Name, value, FindReranker(tags)));
        });
        metrics.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            if (Activity.Current?.TraceId != parent.TraceId) return;
            Assert.Equal("ai.rerank.duration", instrument.Name);
            Assert.Equal("ms", instrument.Unit);
            durations.Add((value, FindReranker(tags)));
        });
        metrics.Start();

        var service = CreateService(fallback
            ? new BedrockLlmReranker(new FakeModel("invalid"))
            : new KeywordReranker());
        await service.RerankAsync("timeout", Candidates, RerankerType.Bedrock, 1, default);

        Assert.NotNull(stopped);
        Assert.Equal("retrieval.rerank", stopped.OperationName);
        Assert.Equal("Bedrock", stopped.GetTagItem("reranker.requested"));
        Assert.Equal(fallback ? "Keyword" : "Bedrock", stopped.GetTagItem("reranker.applied"));
        Assert.Equal(2, stopped.GetTagItem("candidate.count"));
        Assert.Equal(1, stopped.GetTagItem("top_k"));
        Assert.Equal(fallback, stopped.GetTagItem("fallback.used"));
        Assert.Contains(("ai.rerank.requests", 1L, "Bedrock"), counters);
        Assert.Equal(fallback ? 1 : 0, counters.Count(x => x.Name == "ai.rerank.fallbacks"));
        var duration = Assert.Single(durations);
        Assert.True(duration.Value >= 0);
        Assert.Equal("Bedrock", duration.Reranker);
    }

    private static string? FindReranker(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        foreach (var tag in tags)
            if (tag.Key == "reranker") return tag.Value?.ToString();
        return null;
    }

    [Fact]
    public async Task Adapter_UsesExistingModelAndStatelessNonStreamingRequest()
    {
        var invoker = new FakeInvoker();
        var model = new BedrockRerankingModel(invoker,
            Options.Create(new ChatModelOptions { ChatModel = "existing-model" }));
        using var cts = new CancellationTokenSource();
        Assert.Equal("{}", await model.GenerateAsync("system", "user", cts.Token));
        Assert.Equal(cts.Token, invoker.Token);
        var request = Assert.IsType<ModelRequest>(invoker.Request);
        Assert.Equal("existing-model", request.ModelId);
        Assert.Equal(1024, request.InferenceConfig.MaxTokens);
        Assert.Equal(0f, request.InferenceConfig.Temperature);
        Assert.Null(request.Tools);
        Assert.Equal("system", Assert.Single(request.System!).Text);
        Assert.Equal("user", Assert.Single(Assert.Single(request.Messages).Content).Text);
    }

    [Theory]
    [InlineData("max_tokens", "partial")]
    [InlineData("end_turn", " ")]
    public async Task Adapter_RejectsIncompleteOrEmptyOutput(string stop, string text)
    {
        var model = new BedrockRerankingModel(new FakeInvoker { Stop = stop, Text = text },
            Options.Create(new ChatModelOptions { ChatModel = "model" }));
        await Assert.ThrowsAsync<InvalidDataException>(() => model.GenerateAsync("s", "u", default));
    }

    [Fact]
    public async Task LlmReranker_UsesPromptAndPositionalIdsAndPreservesCandidateValues()
    {
        var model = new FakeModel("""{"results":[{"id":2,"score":0.8},{"id":1,"score":0.8}]}""");
        var results = await new BedrockLlmReranker(model).RerankAsync("query", Candidates);
        Assert.Equal(LlmRerankPrompts.SystemPrompt, model.System);
        using var input = JsonDocument.Parse(model.User!);
        Assert.Equal("query", input.RootElement.GetProperty("query").GetString());
        Assert.Equal(1, input.RootElement.GetProperty("candidates")[0].GetProperty("id").GetInt32());
        Assert.Equal(new[] { "second", "first" }, results.Select(x => x.ChunkId));
        Assert.Equal(new[] { 1, 2 }, results.Select(x => x.NewRank));
        Assert.Equal(0.4, results[0].RetrievalScore);
        Assert.Equal("timeout", results[0].Content);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"results\":[]}")]
    [InlineData("{\"results\":[null,null]}")]
    [InlineData("{\"results\":[{\"id\":1,\"score\":0.2},{\"id\":1,\"score\":0.5}]}")]
    [InlineData("{\"results\":[{\"id\":0,\"score\":0.2},{\"id\":2,\"score\":0.5}]}")]
    [InlineData("{\"results\":[{\"id\":1,\"score\":-0.1},{\"id\":2,\"score\":1.1}]}")]
    public async Task LlmReranker_RejectsInvalidScores(string json)
        => await Assert.ThrowsAsync<InvalidDataException>(() =>
            new BedrockLlmReranker(new FakeModel(json)).RerankAsync("q", Candidates));

    [Fact]
    public async Task EmptyCandidates_DoNotInvokeModel()
    {
        var model = new FakeModel("invalid");
        Assert.Empty(await new BedrockLlmReranker(model).RerankAsync("q", []));
        Assert.Null(model.User);
    }

    [Fact]
    public async Task Service_FallsBackOnInvalidJsonAndTruncatesAfterRanking()
    {
        var service = CreateService(new BedrockLlmReranker(new FakeModel("invalid")));
        var response = await service.RerankAsync("timeout", Candidates, RerankerType.Bedrock, 1, default);
        Assert.Equal("Bedrock", response.RequestedReranker);
        Assert.Equal("Keyword", response.AppliedReranker);
        Assert.True(response.FallbackUsed);
        Assert.Equal(2, response.CandidateCount);
        Assert.Equal("second", Assert.Single(response.Results).ChunkId);
    }

    [Fact]
    public async Task Service_DoesNotFallbackOnCallerCancellation()
    {
        using var cts = new CancellationTokenSource();
        var service = CreateService(new DelegateReranker((_, _, _) =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.RerankAsync("q", Candidates, RerankerType.Bedrock, 1, cts.Token));
    }

    [Fact]
    public async Task Service_FallsBackOnInternalTimeout()
    {
        var service = CreateService(new DelegateReranker((_, _, _) => throw new OperationCanceledException()));
        Assert.True((await service.RerankAsync("q", Candidates, RerankerType.Bedrock, 1, default)).FallbackUsed);
    }

    [Fact]
    public void Registrations_ResolveBothKeyedRerankersAndService()
    {
        var services = new ServiceCollection().AddLogging().AddApplication();
        services.AddSingleton<IRerankingModel>(new FakeModel("{}"));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.IsType<KeywordReranker>(scope.ServiceProvider.GetRequiredKeyedService<IReranker>(RerankerType.Keyword));
        Assert.IsType<BedrockLlmReranker>(scope.ServiceProvider.GetRequiredKeyedService<IReranker>(RerankerType.Bedrock));
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<RerankingService>());
    }

    [Fact]
    public async Task Controller_RetrievesRequestedCandidatesAndMapsFusionScore()
    {
        var hybrid = new FakeHybrid();
        var controller = new SearchController(null!, hybrid, CreateService(new KeywordReranker()));
        var result = await controller.Rerank(new RerankSearchRequest
            { Query = "timeout", CandidateCount = 10, TopK = 1 }, default);
        Assert.Equal(10, hybrid.Request!.TopK);
        var response = Assert.IsType<RerankingResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(0.75, Assert.Single(response.Results).RetrievalScore);
        Assert.False(response.FallbackUsed);
    }

    [Fact]
    public async Task Controller_RejectsTopKExceedingCandidateCount()
    {
        var hybrid = new FakeHybrid();
        var controller = new SearchController(null!, hybrid, CreateService(new KeywordReranker()));
        var result = await controller.Rerank(new RerankSearchRequest
            { Query = "q", CandidateCount = 1, TopK = 2 }, default);
        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Null(hybrid.Request);
    }

    private static RerankingService CreateService(IReranker bedrock) =>
        new(new KeywordReranker(), bedrock, NullLogger<RerankingService>.Instance);

    private sealed class FakeModel(string response) : IRerankingModel
    {
        public string? System { get; private set; }
        public string? User { get; private set; }
        public Task<string> GenerateAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            System = systemPrompt;
            User = userPrompt;
            return Task.FromResult(response);
        }
    }

    private sealed class FakeInvoker : IModelInvoker
    {
        public string Stop { get; init; } = "end_turn";
        public string Text { get; init; } = "{}";
        public ModelRequest? Request { get; private set; }
        public CancellationToken Token { get; private set; }
        public Task<ModelResponse> InvokeAsync(ModelRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            Token = cancellationToken;
            return Task.FromResult(new ModelResponse(new ModelOutput(new ModelMessage
                { Content = [new ModelContent { Text = Text }] }), null, Stop));
        }
        public IAsyncEnumerable<ChatStreamEvent> StreamAsync(ModelRequest request, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Streaming must not be used.");
    }

    private sealed class DelegateReranker(Func<string, IReadOnlyList<RerankCandidate>, CancellationToken,
        Task<IReadOnlyList<RerankedResult>>> execute) : IReranker
    {
        public Task<IReadOnlyList<RerankedResult>> RerankAsync(string query,
            IReadOnlyList<RerankCandidate> candidates, CancellationToken cancellationToken = default)
            => execute(query, candidates, cancellationToken);
    }

    private sealed class FakeHybrid : IHybridSearchService
    {
        public HybridSearchRequest? Request { get; private set; }
        public Task<HybridSearchResponse> SearchAsync(HybridSearchRequest request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HybridSearchResponse(
                [new("chunk", "doc", "timeout", 0.75, null)], false, [], null));
        }
    }
}
