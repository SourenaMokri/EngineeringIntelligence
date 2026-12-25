using System.Diagnostics;

namespace EngineeringIntelligence.AI.Core;

// One scope per physical provider attempt, shared by buffered and streaming invocation.
public sealed class AiInvocationAccounting(AiUsageLedger ledger, AiOperationObserver observer, AiMetrics metrics)
{
    public Attempt Begin(string modelId, int maxOutputTokens, bool simulated = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputTokens);
        var reservation = ledger.Reserve(modelId, maxOutputTokens, simulated);
        return new Attempt(ledger, reservation, observer.Begin("model", modelId, simulated), metrics, modelId, simulated);
    }

    public sealed class Attempt(AiUsageLedger ledger, Guid reservation, AiOperationScope operation,
        AiMetrics metrics, string modelId, bool simulated) : IDisposable
    {
        private bool _completed;
        private bool _failed;
        private bool _cancelled;
        private bool _disposed;
        private readonly long _started = Stopwatch.GetTimestamp();
        public void Complete(int? inputTokens, int? outputTokens)
        {
            if (_completed || inputTokens is null || outputTokens is null) return;
            ledger.Complete(reservation, inputTokens.Value, outputTokens.Value);
            _completed = true;
        }
        public void Fail(Exception exception, CancellationToken cancellationToken)
        {
            _failed = true;
            _cancelled = exception is OperationCanceledException && cancellationToken.IsCancellationRequested;
            operation.Fail(exception, cancellationToken);
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (!_completed) ledger.MarkUnknown(reservation);
            var latencyMs = Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
            if (_cancelled) metrics.RecordCancellation(modelId, latencyMs, simulated);
            else if (_failed) metrics.RecordFailure(modelId, latencyMs, simulated);
            else metrics.RecordSuccess(modelId, latencyMs, simulated);
            operation.Dispose();
        }
    }
}
