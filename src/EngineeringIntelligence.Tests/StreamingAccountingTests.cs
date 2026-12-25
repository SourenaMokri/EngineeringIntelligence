using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class StreamingAccountingTests
{
    [Fact]
    public async Task Stream_UsageIsAccountedOnceAndReleasesCapacity()
    {
        var (costs, ledger, accounting) = CreateAccounting();
        using var limiter = new AiConcurrencyLimiter(new AiLimitOptions());
        var executor = new StreamingModelExecutor(limiter, accounting, Options.Create(new AiResilienceOptions()), costs);
        var calls = 0;
        async IAsyncEnumerable<ChatStreamEvent> Execute(ModelRequest _, [EnumeratorCancellation] CancellationToken ct)
        {
            calls++;
            yield return new ChatStreamEvent("delta", "text");
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            yield return new ChatStreamEvent("usage", InputTokens: 5, OutputTokens: 3);
            yield return new ChatStreamEvent("usage", InputTokens: 5, OutputTokens: 3);
            yield return new ChatStreamEvent("completed");
        }
        await foreach (var _ in executor.ExecuteAsync(ModelRequests.Text("model", null, "question"), Execute)) { }
        Assert.Equal(1, calls);
        Assert.Equal(1, ledger.GetReport().Daily.AttemptCount);
        Assert.Equal(5, ledger.GetReport().Daily.InputTokens);
        Assert.Equal(3, ledger.GetReport().Daily.OutputTokens);
        Assert.Equal(2, limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    [Fact]
    public async Task Stream_FailureAfterDeltaIsNeverRetriedAndKeepsUnknownReservation()
    {
        var (costs, ledger, accounting) = CreateAccounting();
        using var limiter = new AiConcurrencyLimiter(new AiLimitOptions());
        var executor = new StreamingModelExecutor(limiter, accounting, Options.Create(new AiResilienceOptions()), costs);
        var calls = 0;
        async IAsyncEnumerable<ChatStreamEvent> Execute(ModelRequest _, [EnumeratorCancellation] CancellationToken ct)
        {
            calls++;
            yield return new ChatStreamEvent("delta", "text");
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            throw new AiProviderException(AiProviderFailure.Unavailable, new Exception("private provider payload"));
        }
        var received = new List<ChatStreamEvent>();
        await Assert.ThrowsAsync<AiProviderException>(async () =>
        {
            await foreach (var item in executor.ExecuteAsync(ModelRequests.Text("model", null, "question"), Execute))
                received.Add(item);
        });
        Assert.Single(received);
        Assert.Equal(1, calls);
        Assert.Equal(1, ledger.GetReport().Daily.UnknownCount);
        Assert.Equal(2, limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    [Fact]
    public async Task Stream_CancellationDisposesProviderAndReleasesCapacity()
    {
        var (costs, ledger, accounting) = CreateAccounting();
        using var limiter = new AiConcurrencyLimiter(new AiLimitOptions());
        var executor = new StreamingModelExecutor(limiter, accounting, Options.Create(new AiResilienceOptions()), costs);
        var disposed = false;
        async IAsyncEnumerable<ChatStreamEvent> Execute(ModelRequest _, [EnumeratorCancellation] CancellationToken ct)
        {
            try
            {
                yield return new ChatStreamEvent("delta", "text");
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            finally { disposed = true; }
        }
        using var cancellation = new CancellationTokenSource();
        await using (var stream = executor.ExecuteAsync(ModelRequests.Text("model", null, "question"), Execute, cancellation.Token).GetAsyncEnumerator())
        {
            Assert.True(await stream.MoveNextAsync());
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.MoveNextAsync().AsTask());
        }
        Assert.True(disposed);
        Assert.Equal(1, ledger.GetReport().Daily.UnknownCount);
        Assert.Equal(2, limiter.GetStatistics()!.CurrentAvailablePermits);
    }

    [Fact]
    public void Ledger_EmitsTokenAndCostMetricsExactlyOnce()
    {
        var (_, ledger, _) = CreateAccounting();
        using var activity = new Activity("usage-test").Start();
        var inputs = 0L;
        var outputs = 0L;
        var cost = 0d;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == AiTelemetry.Name) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
        {
            if (Activity.Current?.TraceId != activity.TraceId) return;
            if (instrument.Name == "ai.tokens.input") inputs += value;
            if (instrument.Name == "ai.tokens.output") outputs += value;
        });
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
        {
            if (Activity.Current?.TraceId == activity.TraceId && instrument.Name == "ai.cost.usd") cost += value;
        });
        listener.Start();
        var id = ledger.Reserve("model", 10);
        ledger.Complete(id, 5, 3);
        ledger.Complete(id, 5, 3);
        Assert.Equal(5, inputs);
        Assert.Equal(3, outputs);
        Assert.Equal(0.000008d, cost);
    }

    private static (IOptions<AiCostOptions>, AiUsageLedger, AiInvocationAccounting) CreateAccounting()
    {
        var costs = Options.Create(new AiCostOptions
        {
            DailyBudgetUsd = 1,
            MonthlyBudgetUsd = 1,
            Models = [new ModelPricing { ModelId = "model", InputReservationTokens = 100,
                InputPricePerMillion = 1, OutputPricePerMillion = 1 }]
        });
        var ledger = new AiUsageLedger(costs, new AiCostCalculator(costs));
        return (costs, ledger, new AiInvocationAccounting(ledger, new AiOperationObserver(NullLogger<AiOperationObserver>.Instance), new AiMetrics()));
    }
}
