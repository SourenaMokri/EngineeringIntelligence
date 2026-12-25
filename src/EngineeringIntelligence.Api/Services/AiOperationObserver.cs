using System.Diagnostics;

namespace EngineeringIntelligence.Api.Services;

public sealed class AiOperationObserver(
    ILogger<AiOperationObserver> logger)
{
    public async Task<T> ObserveAsync<T>(
        string operationType,
        string operationName,
        bool simulated,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        using var activity =
            AiTelemetry.ActivitySource.StartActivity(
                $"ai.{operationType}.{operationName}");

        activity?.SetTag("ai.operation.type", operationType);
        activity?.SetTag("ai.operation.name", operationName);
        activity?.SetTag("ai.simulated", simulated);

        var started = Stopwatch.GetTimestamp();
        var status = "success";

        try
        {
            return await operation(cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            status = "cancelled";
            throw;
        }
        catch (Exception exception)
        {
            status = "failure";

            activity?.SetStatus(ActivityStatusCode.Error);

            activity?.SetTag(
                "error.type",
                exception.GetType().Name);

            throw;
        }
        finally
        {
            var duration =
                Stopwatch.GetElapsedTime(started);

            var tags = new TagList
            {
                { "operation_type", operationType },
                { "operation_name", operationName },
                { "simulated", simulated },
                { "status", status }
            };

            AiTelemetry.Operations.Add(1, tags);

            AiTelemetry.OperationDuration.Record(
                duration.TotalSeconds,
                tags);

            activity?.SetTag("ai.status", status);

            logger.LogInformation(
                "AI operation {OperationType} {OperationName} " +
                "completed with status {Status} in {DurationMs} ms. " +
                "Simulated: {Simulated}, TraceId: {TraceId}",
                operationType,
                operationName,
                status,
                duration.TotalMilliseconds,
                simulated,
                Activity.Current?.TraceId.ToString());
        }
    }
}
