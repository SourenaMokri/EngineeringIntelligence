using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Core;

public sealed class StreamingModelExecutor(
    AiConcurrencyLimiter limiter,
    AiInvocationAccounting accounting,
    IOptions<AiResilienceOptions> resilience,
    IOptions<AiCostOptions> costs)
{
    public async IAsyncEnumerable<ChatStreamEvent> ExecuteAsync(
        ModelRequest request,
        Func<ModelRequest, CancellationToken, IAsyncEnumerable<ChatStreamEvent>> execute,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ModelRequestValidator.Validate(request);
        AiTelemetry.RecordInvocation(request.ModelId, streaming: true);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(resilience.Value.TotalTimeoutSeconds));
        using var lease = await limiter.AcquireAsync(deadline.Token);
        using var attempt = accounting.Begin(request.ModelId,
            request.InferenceConfig.MaxTokens ?? costs.Value.DefaultMaxOutputTokens);
        await using var stream = execute(request, deadline.Token).GetAsyncEnumerator(deadline.Token);
        var finished = false;
        try
        {
            while (await MoveNextAsync(stream, attempt, deadline.Token, cancellationToken))
            {
                var item = stream.Current;
                if (item.EventType == "usage") attempt.Complete(item.InputTokens, item.OutputTokens);
                if (item.EventType == "error") attempt.Fail(new InvalidOperationException("Incomplete model stream."), cancellationToken);
                finished |= item.EventType is "completed" or "error";
                yield return item;
            }
        }
        finally
        {
            if (!finished) attempt.Fail(new OperationCanceledException(cancellationToken), cancellationToken);
        }
    }

    private static async Task<bool> MoveNextAsync(IAsyncEnumerator<ChatStreamEvent> stream,
        AiInvocationAccounting.Attempt attempt, CancellationToken deadline, CancellationToken caller)
    {
        try { return await stream.MoveNextAsync(); }
        catch (OperationCanceledException exception) when (deadline.IsCancellationRequested && !caller.IsCancellationRequested)
        {
            var timeout = new TimeoutException("The AI stream exceeded its time limit.", exception);
            attempt.Fail(timeout, caller);
            throw timeout;
        }
        catch (Exception exception)
        {
            attempt.Fail(exception, caller);
            throw;
        }
    }
}
