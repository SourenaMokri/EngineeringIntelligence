namespace EngineeringIntelligence.AI.Core;

// One scope per physical provider attempt, shared by buffered and streaming invocation.
public sealed class AiInvocationAccounting(AiUsageLedger ledger, AiOperationObserver observer)
{
    public Attempt Begin(string modelId, int maxOutputTokens, bool simulated = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputTokens);
        var reservation = ledger.Reserve(modelId, maxOutputTokens, simulated);
        return new Attempt(ledger, reservation, observer.Begin("model", modelId, simulated));
    }

    public sealed class Attempt(AiUsageLedger ledger, Guid reservation, AiOperationScope operation) : IDisposable
    {
        private bool _completed;
        private bool _disposed;
        public void Complete(int? inputTokens, int? outputTokens)
        {
            if (_completed || inputTokens is null || outputTokens is null) return;
            ledger.Complete(reservation, inputTokens.Value, outputTokens.Value);
            _completed = true;
        }
        public void Fail(Exception exception, CancellationToken cancellationToken)
        {
            operation.Fail(exception, cancellationToken);
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (!_completed) ledger.MarkUnknown(reservation);
            operation.Dispose();
        }
    }
}
