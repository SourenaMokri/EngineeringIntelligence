using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using System.Text.Json;
using Amazon;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime;
using EngineeringIntelligence.AI.Bedrock;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class TitanEmbeddingServiceTests
{
    [Theory]
    [InlineData(512, false)]
    [InlineData(1024, true)]
    public async Task Embed_UsesExplicitProfileForPayloadModelAndValidation(int dimensions, bool normalize)
    {
        var vector = UnitVector(dimensions);
        if (!normalize) vector[0] = 2;
        using var client = new FakeBedrockClient { Vector = vector, FailuresRemaining = 1 };
        using var fixture = new Fixture(client, dimensions: 256, normalize: !normalize);
        IEmbeddingService service = fixture.Service;
        var profile = new EmbeddingProfile(Guid.NewGuid(), "v2", "profile-model", dimensions, normalize);
        var result = await service.EmbedAsync("text", profile);
        Assert.Equal(profile.ModelId, result.ModelId);
        Assert.Equal(vector, result.Embedding);
        Assert.All(client.ModelIds, model => Assert.Equal(profile.ModelId, model));
        Assert.Equal(2, client.RequestBodies.Count);
        Assert.Single(client.RequestBodies.Distinct());
        using var payload = JsonDocument.Parse(client.RequestBodies[0]);
        Assert.Equal(dimensions, payload.RootElement.GetProperty("dimensions").GetInt32());
        Assert.Equal(normalize, payload.RootElement.GetProperty("normalize").GetBoolean());
    }

    [Fact]
    public async Task Embed_RejectsResponseMatchingConfigurationInsteadOfProfile()
    {
        using var client = new FakeBedrockClient { Vector = UnitVector(256) };
        using var fixture = new Fixture(client);
        var profile = new EmbeddingProfile(Guid.NewGuid(), "v2", "profile-model", 512, true);
        var error = await Assert.ThrowsAsync<AiProviderException>(() => fixture.Service.EmbedAsync("text", profile));
        Assert.Equal(AiProviderFailure.InvalidResponse, error.Failure);
        Assert.Contains("Expected 512 dimensions", error.InnerException!.Message);
        Assert.Single(client.RequestBodies);
    }

    [Theory]
    [InlineData(256)]
    [InlineData(512)]
    [InlineData(1024)]
    public async Task Embed_UsesConfiguredModelPayloadAndReturnsGeneratedVector(int dimensions)
    {
        using var client = new FakeBedrockClient { Vector = UnitVector(dimensions) };
        using var fixture = new Fixture(client, dimensions);
        var result = await fixture.Service.EmbedAsync("Database connection timeout");
        Assert.Equal("amazon.titan-embed-text-v2:0", result.ModelId);
        Assert.Equal(dimensions, result.Dimensions);
        Assert.Equal(3, result.InputTokens);
        Assert.True(result.DurationMs >= 0);
        Assert.Equal(client.Vector, result.Embedding);
        Assert.Equal(result.ModelId, Assert.Single(client.ModelIds));
        Assert.Equal("application/json", client.ContentType);
        Assert.Equal("application/json", client.Accept);
        using var payload = JsonDocument.Parse(Assert.Single(client.RequestBodies));
        Assert.Equal(3, payload.RootElement.EnumerateObject().Count());
        Assert.Equal("Database connection timeout", payload.RootElement.GetProperty("inputText").GetString());
        Assert.Equal(dimensions, payload.RootElement.GetProperty("dimensions").GetInt32());
        Assert.True(payload.RootElement.GetProperty("normalize").GetBoolean());
        Assert.False(client.LastRequestStream!.CanRead);
        Assert.False(client.LastResponseStream!.CanRead);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Embed_RejectsMissingTextWithoutCallingBedrock(string? text)
    {
        using var client = new FakeBedrockClient();
        using var fixture = new Fixture(client);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => fixture.Service.EmbedAsync(text!));
        Assert.Empty(client.RequestBodies);
    }

    [Theory]
    [InlineData(50_000, true)]
    [InlineData(50_001, false)]
    public async Task Embed_EnforcesMaximumInputLength(int length, bool valid)
    {
        using var client = new FakeBedrockClient();
        using var fixture = new Fixture(client);
        if (valid) Assert.Equal(256, (await fixture.Service.EmbedAsync(new string('x', length))).Dimensions);
        else await Assert.ThrowsAsync<ArgumentException>(() => fixture.Service.EmbedAsync(new string('x', length)));
        Assert.Equal(valid ? 1 : 0, client.RequestBodies.Count);
    }

    [Theory]
    [InlineData("null-body")]
    [InlineData("empty-body")]
    [InlineData("null-json")]
    [InlineData("empty-vector")]
    [InlineData("null-vector")]
    [InlineData("wrong-dimensions")]
    [InlineData("non-finite")]
    [InlineData("malformed-json")]
    [InlineData("negative-tokens")]
    public async Task Embed_RejectsInvalidProviderResponsesWithoutRetry(string scenario)
    {
        using var client = new FakeBedrockClient();
        client.Handler = (_, _) => Task.FromResult(scenario == "null-body" ? new InvokeModelResponse() : Response(scenario switch
        {
            "empty-body" => "",
            "null-json" => "null",
            "empty-vector" => "{\"embedding\":[],\"inputTextTokenCount\":3}",
            "null-vector" => "{\"embedding\":null,\"inputTextTokenCount\":3}",
            "wrong-dimensions" => "{\"embedding\":[1,0],\"inputTextTokenCount\":3}",
            "non-finite" => "{\"embedding\":[1e40," + string.Join(',', Enumerable.Repeat("0", 255)) + "],\"inputTextTokenCount\":3}",
            "negative-tokens" => JsonSerializer.Serialize(new { embedding = UnitVector(256), inputTextTokenCount = -1 }),
            _ => "invalid-json"
        }));
        using var fixture = new Fixture(client);
        var exception = await Assert.ThrowsAsync<AiProviderException>(() => fixture.Service.EmbedAsync("text"));
        Assert.Equal(AiProviderFailure.InvalidResponse, exception.Failure);
        Assert.Single(client.RequestBodies);
        Assert.Equal(2, fixture.Limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    [Theory]
    [InlineData(true, 1f, true)]
    [InlineData(true, 1.0005f, true)]
    [InlineData(true, 1.01f, false)]
    [InlineData(true, 0f, false)]
    [InlineData(false, 2f, true)]
    public async Task Embed_ValidatesMagnitudeOnlyWhenNormalizationEnabled(bool normalize, float firstValue, bool valid)
    {
        using var client = new FakeBedrockClient { Vector = new float[256] };
        client.Vector[0] = firstValue;
        using var fixture = new Fixture(client, normalize: normalize);
        if (valid) Assert.Equal(firstValue, (await fixture.Service.EmbedAsync("text")).Embedding[0]);
        else Assert.Equal(AiProviderFailure.InvalidResponse,
            (await Assert.ThrowsAsync<AiProviderException>(() => fixture.Service.EmbedAsync("text"))).Failure);
        using var payload = JsonDocument.Parse(client.RequestBodies[0]);
        Assert.Equal(normalize, payload.RootElement.GetProperty("normalize").GetBoolean());
    }

    [Fact]
    public async Task Embed_PropagatesCancellationAndReleasesPermit()
    {
        using var client = new FakeBedrockClient();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Handler = async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Unreachable.");
        };
        using var fixture = new Fixture(client);
        using var cancellation = new CancellationTokenSource();
        var request = fixture.Service.EmbedAsync("text", cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Single(client.RequestBodies);
        Assert.Equal(2, fixture.Limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    [Fact]
    public async Task Embed_AlreadyCancelledDoesNotCallBedrock()
    {
        using var client = new FakeBedrockClient();
        using var fixture = new Fixture(client);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.EmbedAsync("text", new CancellationToken(true)));
        Assert.Empty(client.RequestBodies);
    }

    [Fact]
    public async Task Embed_ClassifiesBedrockValidationErrorsWithoutRetry()
    {
        using var parent = new Activity("embedding-failure").Start();
        Activity? completed = null;
        using var activities = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AiTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == parent.TraceId && activity.OperationName == "ai.embedding.generate") completed = activity;
            }
        };
        ActivitySource.AddActivityListener(activities);
        using var client = new FakeBedrockClient();
        client.Handler = (_, _) => throw new AmazonServiceException("private provider payload")
        {
            ErrorCode = "ValidationException",
            StatusCode = HttpStatusCode.BadRequest
        };
        using var fixture = new Fixture(client);
        var exception = await Assert.ThrowsAsync<AiProviderException>(() => fixture.Service.EmbedAsync("text"));
        Assert.Equal(AiProviderFailure.Validation, exception.Failure);
        Assert.Single(client.RequestBodies);
        Assert.DoesNotContain("private provider payload", exception.Message);
        Assert.NotNull(completed);
        Assert.Equal(ActivityStatusCode.Error, completed.Status);
        Assert.Equal(false, completed.GetTagItem("ai.embedding.success"));
        Assert.Equal("failure", completed.GetTagItem("ai.status"));
    }

    [Fact]
    public async Task Embed_RetriesFreshPayloadsAndRecordsTraceAndUsageOnce()
    {
        using var parent = new Activity("embedding-test").Start();
        var spans = new ConcurrentBag<Activity>();
        using var activities = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AiTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => { if (activity.TraceId == parent.TraceId) spans.Add(activity); }
        };
        ActivitySource.AddActivityListener(activities);
        var counts = new Dictionary<string, long>();
        using var metrics = new MeterListener();
        metrics.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == AiTelemetry.Name) listener.EnableMeasurementEvents(instrument);
        };
        metrics.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
        {
            if (Activity.Current?.TraceId == parent.TraceId) counts[instrument.Name] = counts.GetValueOrDefault(instrument.Name) + value;
        });
        metrics.Start();
        using var client = new FakeBedrockClient { FailuresRemaining = 2 };
        using var fixture = new Fixture(client);
        var result = await fixture.Service.EmbedAsync("private input text");
        Assert.Equal(3, client.RequestBodies.Count);
        Assert.Single(client.RequestBodies.Distinct());
        Assert.Equal(3, counts["ai.model.calls"]);
        Assert.Equal(2, counts["ai.model.failures"]);
        Assert.Equal(3, counts["ai.tokens.input"]);
        var span = Assert.Single(spans, span => span.OperationName == "ai.embedding.generate");
        Assert.Equal(ActivityStatusCode.Ok, span.Status);
        Assert.Equal(result.ModelId, span.GetTagItem("gen_ai.request.model"));
        Assert.Equal(256, span.GetTagItem("ai.embedding.dimensions"));
        Assert.Equal(3, span.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.Equal("success", span.GetTagItem("ai.status"));
        Assert.True((double)span.GetTagItem("ai.embedding.duration_ms")! >= 0);
        Assert.DoesNotContain(span.TagObjects, tag => tag.Value is float[] || tag.Value as string == "private input text");
        Assert.DoesNotContain(fixture.Logger.Messages, message => message.Contains("private input text", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProviderRegistration_ReusesClientAndIsolatesEmbeddingCircuitFromChat()
    {
        using var client = new FakeBedrockClient();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bedrock:Region"] = "ap-southeast-2",
            ["Bedrock:ChatModel"] = "apac.amazon.nova-micro-v1:0",
            ["Bedrock:EmbeddingDimensions"] = "256"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.Configure<AiResilienceOptions>(_ => { });
        services.AddSingleton<AiMetrics>();
        services.AddSingleton<AiOperationObserver>();
        services.AddSingleton(new AiLimitOptions());
        services.AddSingleton<AiConcurrencyLimiter>();
        services.AddSingleton<AiResiliencePipeline>();
        services.AddBedrockProvider(configuration);
        services.AddSingleton<IAmazonBedrockRuntime>(client);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var service = first.ServiceProvider.GetRequiredService<IEmbeddingService>();
        Assert.IsType<TitanEmbeddingService>(service);
        Assert.NotSame(service, second.ServiceProvider.GetRequiredService<IEmbeddingService>());
        Assert.Same(client, first.ServiceProvider.GetRequiredService<IAmazonBedrockRuntime>());
        Assert.Same(client, second.ServiceProvider.GetRequiredService<IAmazonBedrockRuntime>());
        Assert.NotSame(provider.GetRequiredService<AiResiliencePipeline>(),
            provider.GetRequiredKeyedService<AiResiliencePipeline>("bedrock-titan-embeddings"));
        Assert.Equal(256, (await service.EmbedAsync("text")).Dimensions);
        Assert.Single(client.RequestBodies);
    }

    [Fact]
    public async Task Embed_UsesSharedConcurrencyLimit()
    {
        using var client = new FakeBedrockClient();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 0;
        client.Handler = async (_, ct) =>
        {
            if (Interlocked.Increment(ref active) == 2) started.TrySetResult();
            await release.Task.WaitAsync(ct);
            return Response(JsonSerializer.Serialize(new { embedding = UnitVector(256), inputTextTokenCount = 3 }));
        };
        using var fixture = new Fixture(client);
        var calls = Enumerable.Range(0, 3).Select(_ => fixture.Service.EmbedAsync("text")).ToArray();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, client.RequestBodies.Count);
            Assert.Equal(1, fixture.Limiter.GetStatistics()!.CurrentQueuedCount);
        }
        finally { release.TrySetResult(); }
        await Task.WhenAll(calls);
        Assert.Equal(3, client.RequestBodies.Count);
        Assert.Equal(2, fixture.Limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    public static float[] UnitVector(int dimensions)
    {
        var vector = new float[dimensions];
        vector[0] = 1;
        return vector;
    }

    private static InvokeModelResponse Response(string json) => new() { Body = new MemoryStream(Encoding.UTF8.GetBytes(json)) };

    private sealed class Fixture : IDisposable
    {
        public AiConcurrencyLimiter Limiter { get; } = new(new AiLimitOptions());
        public RecordingLogger Logger { get; } = new();
        public TitanEmbeddingService Service { get; }
        public Fixture(FakeBedrockClient client, int dimensions = 256, bool normalize = true)
        {
            Service = new TitanEmbeddingService(client,
                Options.Create(new BedrockOptions { EmbeddingDimensions = dimensions, NormalizeEmbeddings = normalize }),
                new AiResiliencePipeline(Options.Create(new AiResilienceOptions { BaseDelayMilliseconds = 1 }), NullLogger<AiResiliencePipeline>.Instance),
                Limiter, new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics()), Logger);
        }
        public void Dispose() => Limiter.Dispose();
    }

    private sealed class RecordingLogger : ILogger<TitanEmbeddingService>
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Enqueue(formatter(state, exception));
    }

    private sealed class FakeBedrockClient() : AmazonBedrockRuntimeClient(new BasicAWSCredentials("test", "test"),
        new AmazonBedrockRuntimeConfig { RegionEndpoint = RegionEndpoint.APSoutheast2, MaxErrorRetry = 0 })
    {
        public float[] Vector { get; set; } = UnitVector(256);
        public List<string> ModelIds { get; } = [];
        public List<string> RequestBodies { get; } = [];
        public string? ContentType { get; private set; }
        public string? Accept { get; private set; }
        public MemoryStream? LastRequestStream { get; private set; }
        public MemoryStream? LastResponseStream { get; private set; }
        public int FailuresRemaining { get; set; }
        public Func<InvokeModelRequest, CancellationToken, Task<InvokeModelResponse>>? Handler { get; set; }
        public override async Task<InvokeModelResponse> InvokeModelAsync(InvokeModelRequest request, CancellationToken cancellationToken = default)
        {
            ContentType = request.ContentType;
            Accept = request.Accept;
            LastRequestStream = request.Body;
            using var reader = new StreamReader(request.Body, leaveOpen: true);
            var body = await reader.ReadToEndAsync(cancellationToken);
            lock (RequestBodies)
            {
                ModelIds.Add(request.ModelId);
                RequestBodies.Add(body);
            }
            if (FailuresRemaining-- > 0) throw new AmazonServiceException("Unavailable") { StatusCode = HttpStatusCode.ServiceUnavailable };
            var response = Handler is not null ? await Handler(request, cancellationToken)
                : Response(JsonSerializer.Serialize(new { embedding = Vector, inputTextTokenCount = 3 }));
            LastResponseStream = response.Body;
            return response;
        }
        public override Task<ConverseResponse> ConverseAsync(ConverseRequest request, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Embedding generation must use InvokeModelAsync.");
    }
}
