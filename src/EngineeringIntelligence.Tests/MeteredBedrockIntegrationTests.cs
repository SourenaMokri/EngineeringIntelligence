using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using Amazon;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime;
using EngineeringIntelligence.AI.Bedrock;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class MeteredBedrockIntegrationTests : IDisposable
{
    private readonly AiConcurrencyLimiter _limiter = new(new AiLimitOptions());

    public void Dispose() => _limiter.Dispose();

    [Fact]
    public async Task Invoker_RecordsEveryRetryAttempt()
    {
        using var activity = new Activity("retry-permit-test").Start();
        var availablePermitsDuringRetries = new List<long>();
        var logicalInvocations = 0L;
        var physicalCalls = 0L;
        var failures = 0L;
        var inputTokens = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == AiTelemetry.Name && instrument.Name is "ai.retries" or "ai.invocations"
                or "ai.model.calls" or "ai.model.failures" or "ai.tokens.input")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
        {
            if (Activity.Current?.TraceId == activity.TraceId)
            {
                if (instrument.Name == "ai.invocations") logicalInvocations += value;
                else if (instrument.Name == "ai.model.calls") physicalCalls += value;
                else if (instrument.Name == "ai.model.failures") failures += value;
                else if (instrument.Name == "ai.tokens.input") inputTokens += value;
                else availablePermitsDuringRetries.Add(_limiter.GetStatistics()!.CurrentAvailablePermits);
            }
        });
        listener.Start();
        using var bedrock = new TestBedrockClient();
        bedrock.FailuresRemaining = 2;
        var (registry, ledger, _) = CreateServices(bedrock);

        await registry.Get("primary").ConverseAsync(CreateRequest());

        Assert.Equal(3, bedrock.Calls.Count);
        Assert.Equal(1, logicalInvocations);
        Assert.Equal(3, physicalCalls);
        Assert.Equal(2, failures);
        Assert.Equal(1, inputTokens);
        var summary = ledger.GetReport().Daily;
        Assert.Equal(3, summary.AttemptCount);
        Assert.Equal(2, summary.UnknownCount);
        Assert.Equal(1, summary.CompletedCount);
        Assert.Equal(2, _limiter.GetStatistics()!.CurrentAvailablePermits);
        Assert.Equal(new long[] { 2, 2 }, availablePermitsDuringRetries);
    }

    [Fact]
    public async Task Invoker_MetersFallbackAndRestoresModelId()
    {
        using var activity = new Activity("fallback-test").Start();
        using var bedrock = new TestBedrockClient();
        bedrock.FailuresRemaining = 3;
        var (registry, ledger, _) = CreateServices(bedrock);
        var request = CreateRequest();

        await registry.Get("primary").ConverseAsync(request, allowFallback: true);

        Assert.Equal(new[] { "primary", "primary", "primary", "fallback" }, bedrock.Calls);
        Assert.Equal("primary", request.ModelId);
        Assert.Equal(4, ledger.GetReport().Daily.AttemptCount);
        Assert.Contains(ledger.GetRecords(), x => x.ModelId == "fallback" && x.Status == "completed");
        var fallbackEvent = Assert.Single(activity.Events, x => x.Name == "ai.fallback");
        Assert.Equal("primary", fallbackEvent.Tags.Single(x => x.Key == "primary_model").Value);
        Assert.Equal("fallback", fallbackEvent.Tags.Single(x => x.Key == "fallback_model").Value);
    }

    [Fact]
    public async Task Invoker_BudgetExceededDuringRetry_StopsWithoutFallback()
    {
        using var bedrock = new TestBedrockClient();
        bedrock.FailuresRemaining = 10;
        var (registry, ledger, _) = CreateServices(bedrock, budget: 0.001001m);

        await Assert.ThrowsAsync<AiBudgetExceededException>(() =>
            registry.Get("primary").ConverseAsync(CreateRequest(), allowFallback: true));

        Assert.Equal(new[] { "primary" }, bedrock.Calls);
        Assert.Single(ledger.GetRecords());
        Assert.Equal("unknown", ledger.GetRecords()[0].Status);
    }

    [Fact]
    public async Task RoutedChat_BudgetExceeded_DoesNotAttemptNextModel()
    {
        using var bedrock = new TestBedrockClient();
        var (registry, ledger, routing) = CreateServices(bedrock, budget: 0m);
        var service = new RoutedChatService(
            new ModelRouter(new ModelCatalog(routing), new RequestClassifier()),
            registry, routing,
            new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics()),
            NullLogger<RoutedChatService>.Instance);

        await Assert.ThrowsAsync<AiBudgetExceededException>(() => service.ChatAsync(
            new RoutedChatRequest { Message = "Hello", AllowFallback = true },
            CancellationToken.None));

        Assert.Empty(bedrock.Calls);
        Assert.Empty(ledger.GetRecords());
    }

    [Fact]
    public async Task Worker_BudgetExceeded_RecordsFailureReason()
    {
        using var activity = new Activity("job-budget-test").Start();
        using var bedrock = new TestBedrockClient();
        var (registry, _, routing) = CreateServices(bedrock, budget: 0m);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiJobs:WorkerCount"] = "1"
            }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IOptions<ModelRoutingOptions>>(routing);
        services.AddSingleton(new ModelCatalog(routing));
        services.AddSingleton<RequestClassifier>();
        services.AddSingleton<ModelRouter>();
        services.AddSingleton<IModelInvokerRegistry>(registry);
        services.AddSingleton(new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics()));
        services.AddSingleton<Microsoft.Extensions.Logging.ILogger<RoutedChatService>>(
            NullLogger<RoutedChatService>.Instance);
        services.AddScoped<RoutedChatService>();
        await using var provider = services.BuildServiceProvider();
        var queue = new AiJobQueue(1);
        var job = new AiJob(new RoutedChatRequest { Message = "Hello" });
        Assert.True(queue.TryEnqueue(job));
        using var worker = new AiJobWorker(queue,
            provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(configuration.GetSection("AiJobs").Get<AiJobOptions>() ?? new()),
            NullLogger<AiJobWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (job.GetSnapshot().Status is "Queued" or "Running")
                await Task.Delay(10, timeout.Token);

            Assert.Equal("Failed", job.GetSnapshot().Status);
            Assert.Equal("ai_budget_exceeded", job.GetSnapshot().Error);
            Assert.Single(activity.Events, x => x.Name == "ai.budget.rejected");
            Assert.Empty(bedrock.Calls);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Registry_SharedLimiter_BoundsConcurrentCallsAcrossModels()
    {
        using var bedrock = new TestBedrockClient();
        var gate = new TaskCompletionSource<ConverseResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        bedrock.Operation = (_, ct) => gate.Task.WaitAsync(ct);
        var (registry, ledger, _) = CreateServices(bedrock);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var first = registry.Get("primary").ConverseAsync(CreateRequest(), timeout.Token);
        var fallbackRequest = CreateRequest();
        fallbackRequest.ModelId = "fallback";
        var second = registry.Get("fallback").ConverseAsync(fallbackRequest, timeout.Token);
        var third = registry.Get("primary").ConverseAsync(CreateRequest(), timeout.Token);

        try
        {
            Assert.Equal(2, bedrock.Calls.Count);
            Assert.Equal(1, _limiter.GetStatistics()!.CurrentQueuedCount);
            Assert.Equal(2, ledger.GetRecords().Count);
        }
        finally
        {
            gate.TrySetResult(TestBedrockClient.CreateResponse());
            await Task.WhenAll(first, second, third);
        }

        Assert.Equal(3, bedrock.Calls.Count);
        Assert.Equal(3, ledger.GetReport().Daily.CompletedCount);
        Assert.Equal(2, _limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    [Fact]
    public async Task Invoker_CancelledInvocation_ReleasesLease()
    {
        using var bedrock = new TestBedrockClient();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bedrock.Operation = async (_, ct) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return TestBedrockClient.CreateResponse();
        };
        var (registry, ledger, _) = CreateServices(bedrock);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var invocation = registry.Get("primary").ConverseAsync(CreateRequest(), cancellation.Token);
        await started.Task.WaitAsync(cancellation.Token);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invocation);
        Assert.Equal(2, _limiter.GetStatistics()!.CurrentAvailablePermits);
        Assert.Equal(1, ledger.GetReport().Daily.UnknownCount);
        Assert.Single(bedrock.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CapacityRejection_DoesNotInvokeProviderMeterOrFallback(bool routed)
    {
        using var bedrock = new TestBedrockClient();
        var (registry, ledger, routing) = CreateServices(bedrock);
        using var first = await _limiter.AcquireAsync(CancellationToken.None);
        using var second = await _limiter.AcquireAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var queued = Enumerable.Range(0, 3)
            .Select(_ => _limiter.AcquireAsync(cancellation.Token)).ToArray();
        using var activity = new Activity("capacity-fallback-test").Start();

        try
        {
            if (routed)
            {
                var service = new RoutedChatService(
                    new ModelRouter(new ModelCatalog(routing), new RequestClassifier()),
                    registry, routing,
                    new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics()),
                    NullLogger<RoutedChatService>.Instance);
                await Assert.ThrowsAsync<AiCapacityExceededException>(() => service.ChatAsync(
                    new RoutedChatRequest { Message = "Hello", AllowFallback = true },
                    CancellationToken.None));
            }
            else
            {
                await Assert.ThrowsAsync<AiCapacityExceededException>(() =>
                    registry.Get("primary").ConverseAsync(CreateRequest(), allowFallback: true));
            }

            Assert.Empty(bedrock.Calls);
            Assert.Empty(ledger.GetRecords());
            Assert.DoesNotContain(activity.Events, x => x.Name is "ai.retry" or "ai.fallback");
        }
        finally
        {
            cancellation.Cancel();
            foreach (var waiting in queued)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        }
    }

    [Fact]
    public async Task Streaming_CancelledProviderCall_ReleasesLease()
    {
        using var bedrock = new TestBedrockClient();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bedrock.StreamOperation = async ct =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("unreachable");
        };
        var (registry, _, _) = CreateServices(bedrock);
        var observer = new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics());
        var chat = new ChatService(
            registry.GetInvoker("primary"),
            Options.Create(new ChatModelOptions { ChatModel = "primary" }),
            new EngineeringToolExecutor(new EngineeringTools(), observer,
                NullLogger<EngineeringToolExecutor>.Instance),
            new ChatToolConfiguration(EngineeringToolDefinitions.Create(), OperationsChatPrompts.SystemPrompt),
            NullLogger<ChatService>.Instance);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var stream = chat.StreamChatAsync("system", "hello", cancellation.Token)
            .GetAsyncEnumerator();
        var next = stream.MoveNextAsync().AsTask();
        await started.Task.WaitAsync(cancellation.Token);

        Assert.Equal(1, _limiter.GetStatistics()!.CurrentAvailablePermits);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
        Assert.Equal(2, _limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    [Theory]
    [InlineData("recover")]
    [InlineData("exhaust")]
    [InlineData("cancel")]
    public async Task Worker_TemporaryCapacity_RetriesWithBoundedCancellableWait(string outcome)
    {
        using var bedrock = new TestBedrockClient();
        var (registry, _, routing) = CreateServices(bedrock);
        using var first = await _limiter.AcquireAsync(CancellationToken.None);
        using var second = await _limiter.AcquireAsync(CancellationToken.None);
        using var queueCancellation = new CancellationTokenSource();
        var waiting = Enumerable.Range(0, 3)
            .Select(_ => _limiter.AcquireAsync(queueCancellation.Token)).ToArray();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiJobs:WorkerCount"] = "1",
                ["AiJobs:CapacityRetryAttempts"] = "1",
                ["AiJobs:CapacityRetryDelaySeconds"] = "1"
            }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IOptions<ModelRoutingOptions>>(routing);
        services.AddSingleton(new ModelCatalog(routing));
        services.AddSingleton<RequestClassifier>();
        services.AddSingleton<ModelRouter>();
        services.AddSingleton<IModelInvokerRegistry>(registry);
        services.AddSingleton(new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics()));
        services.AddSingleton<ILogger<RoutedChatService>>(NullLogger<RoutedChatService>.Instance);
        services.AddScoped<RoutedChatService>();
        await using var provider = services.BuildServiceProvider();
        var queue = new AiJobQueue(1);
        var job = new AiJob(new RoutedChatRequest { Message = "Hello" });
        Assert.True(queue.TryEnqueue(job));
        var logger = new CapacityRetryLogger();
        using var worker = new AiJobWorker(queue,
            provider.GetRequiredService<IServiceScopeFactory>(), Options.Create(configuration.GetSection("AiJobs").Get<AiJobOptions>() ?? new()), logger);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await logger.Deferred.Task.WaitAsync(timeout.Token);
            Assert.Equal("Running", job.GetSnapshot().Status);
            Assert.Empty(bedrock.Calls);

            if (outcome == "recover")
            {
                queueCancellation.Cancel();
                foreach (var pending in waiting)
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
                first.Dispose();
                second.Dispose();
            }
            else if (outcome == "cancel")
            {
                Assert.True(await job.CancelAsync());
            }

            while (job.GetSnapshot().Status is "Queued" or "Running")
                await Task.Delay(10, timeout.Token);

            Assert.Equal(1, logger.RetryCount);
            if (outcome == "recover")
            {
                Assert.Equal("Completed", job.GetSnapshot().Status);
                Assert.Single(bedrock.Calls);
            }
            else
            {
                Assert.Equal(outcome == "cancel" ? "Cancelled" : "Failed", job.GetSnapshot().Status);
                Assert.Equal(outcome == "cancel" ? null : "ai_capacity_exceeded", job.GetSnapshot().Error);
                Assert.Empty(bedrock.Calls);
            }
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            queueCancellation.Cancel();
            foreach (var pending in waiting)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        }
    }

    private sealed class CapacityRetryLogger : ILogger<AiJobWorker>
    {
        public TaskCompletionSource Deferred { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int RetryCount { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).Contains("deferred for capacity", StringComparison.Ordinal))
            {
                RetryCount++;
                Deferred.TrySetResult();
            }
        }
    }

    private static ConverseRequest CreateRequest() => new()
    {
        ModelId = "primary",
        InferenceConfig = new InferenceConfiguration { MaxTokens = 1 }
    };

    private (ModelInvokerRegistry, AiUsageLedger, IOptions<ModelRoutingOptions>) CreateServices(
        TestBedrockClient bedrock, decimal budget = 1m)
    {
        var routing = Options.Create(new ModelRoutingOptions
        {
            SimulationMode = false,
            Models =
            [
                new ModelDefinition { Name = "primary", ModelId = "primary", Enabled = true, QualityTier = 1 },
                new ModelDefinition { Name = "fallback", ModelId = "fallback", Enabled = true, QualityTier = 2 }
            ]
        });
        var costs = Options.Create(new AiCostOptions
        {
            DailyBudgetUsd = budget,
            MonthlyBudgetUsd = budget,
            Models = routing.Value.Models.Select(model => new ModelPricing
            {
                ModelId = model.ModelId,
                InputReservationTokens = 1000,
                InputPricePerMillion = 1m,
                OutputPricePerMillion = 1m
            }).ToList()
        });
        var ledger = new AiUsageLedger(costs, new AiCostCalculator(costs));
        var executor = new MeteredBedrockExecutor(
            new AiInvocationAccounting(ledger, new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics())), costs);
        var registry = new ModelInvokerRegistry(new ModelCatalog(routing), bedrock,
            Options.Create(new AiResilienceOptions
            {
                BaseDelayMilliseconds = 1,
                FallbackModelId = "fallback"
            }), executor, _limiter, NullLoggerFactory.Instance,
            new StreamingModelExecutor(_limiter,
                new AiInvocationAccounting(ledger, new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics())),
                Options.Create(new AiResilienceOptions()), costs));
        return (registry, ledger, routing);
    }

    private sealed class TestBedrockClient() : AmazonBedrockRuntimeClient(
        new BasicAWSCredentials("test", "test"),
        new AmazonBedrockRuntimeConfig { RegionEndpoint = RegionEndpoint.APSoutheast2, MaxErrorRetry = 0 })
    {
        public List<string> Calls { get; } = [];
        public int FailuresRemaining { get; set; }
        public Func<ConverseRequest, CancellationToken, Task<ConverseResponse>>? Operation { get; set; }
        public Func<CancellationToken, Task<ConverseStreamResponse>>? StreamOperation { get; set; }

        public override Task<ConverseStreamResponse> ConverseStreamAsync(
            ConverseStreamRequest request, CancellationToken cancellationToken = default)
        {
            return StreamOperation!(cancellationToken);
        }

        public override Task<ConverseResponse> ConverseAsync(
            ConverseRequest request, CancellationToken cancellationToken = default)
        {
            lock (Calls)
            {
                Calls.Add(request.ModelId);
            }
            if (Operation is not null)
                return Operation(request, cancellationToken);
            if (FailuresRemaining-- > 0)
                throw new SimulatedAiException(HttpStatusCode.ServiceUnavailable, "Unavailable");

            return Task.FromResult(CreateResponse());
        }

        public static ConverseResponse CreateResponse() => new()
        {
            Usage = new TokenUsage { InputTokens = 1, OutputTokens = 1 },
            Output = new ConverseOutput
            {
                Message = new Message { Content = [new ContentBlock { Text = "answer" }] }
            }
        };
    }
}
