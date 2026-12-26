using System.Diagnostics;

namespace EngineeringIntelligence.AI.Core;

public sealed class AiOperationObserver(ILogger<AiOperationObserver> logger, AiMetrics metrics)
{
    public AiOperationScope Begin(string operationType, string operationName, bool simulated)
        => new(operationType, operationName, simulated, logger, metrics);

    public async Task<T> ObserveAsync<T>(string operationType, string operationName, bool simulated,
        Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        using var scope = Begin(operationType, operationName, simulated);
        try { return await operation(cancellationToken); }
        catch (Exception exception)
        {
            scope.Fail(exception, cancellationToken);
            throw;
        }
    }
}

public sealed class AiOperationScope : IDisposable
{
    private readonly string _type;
    private readonly string _name;
    private readonly bool _simulated;
    private readonly ILogger _logger;
    private readonly Activity? _activity;
    private readonly AiMetrics _metrics;
    private readonly long _started = Stopwatch.GetTimestamp();
    private string _status = "success";
    private bool _disposed;

    public Activity? Activity => _activity;

    internal AiOperationScope(string type, string name, bool simulated, ILogger logger, AiMetrics metrics)
    {
        (_type, _name, _simulated, _logger) = (type, name, simulated, logger);
        _metrics = metrics;
        _activity = AiTelemetry.ActivitySource.StartActivity($"ai.{type}.{name}");
        _activity?.SetTag("ai.operation.type", type);
        _activity?.SetTag("ai.operation.name", name);
        _activity?.SetTag("ai.simulated", simulated);
    }

    public void Fail(Exception exception, CancellationToken cancellationToken)
    {
        _status = exception is OperationCanceledException && cancellationToken.IsCancellationRequested
            ? "cancelled" : "failure";
        if (_status == "failure") _activity?.SetStatus(ActivityStatusCode.Error);
        _activity?.SetTag("error.type", exception.GetType().Name);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var duration = Stopwatch.GetElapsedTime(_started);
        if (_type == "model")
        {
            if (_status == "cancelled") _metrics.RecordCancellation(_name, duration.TotalMilliseconds, _simulated);
            else if (_status == "failure") _metrics.RecordFailure(_name, duration.TotalMilliseconds, _simulated);
            else _metrics.RecordSuccess(_name, duration.TotalMilliseconds, _simulated);
        }
        var tags = new TagList
        {
            { "operation_type", _type }, { "operation_name", _name },
            { "simulated", _simulated }, { "status", _status }
        };
        AiTelemetry.Operations.Add(1, tags);
        AiTelemetry.OperationDuration.Record(duration.TotalSeconds, tags);
        _activity?.SetTag("ai.status", _status);
        _logger.LogInformation(
            "AI operation {OperationType} {OperationName} completed with status {Status} in {DurationMs} ms. " +
            "Simulated: {Simulated}, TraceId: {TraceId}",
            _type, _name, _status, duration.TotalMilliseconds, _simulated, Activity.Current?.TraceId.ToString());
        _activity?.Dispose();
    }
}
