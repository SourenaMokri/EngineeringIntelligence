using System.Diagnostics;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace EngineeringIntelligence.AI.Core;

public sealed class RoutedChatService(
    ModelRouter router,
    IModelInvokerRegistry registry,
    IOptions<ModelRoutingOptions> options,
    AiOperationObserver observer,
    ILogger<RoutedChatService> logger)
{
    public Task<RoutedChatResponse> ChatAsync(
        RoutedChatRequest request,
        CancellationToken cancellationToken,
        bool simulatePrimaryFailure = false)
    {
        return observer.ObserveAsync(
            operationType: "request",
            operationName: "routed_chat",
            simulated: options.Value.SimulationMode,
            operation: ct => ExecuteChatAsync(request, ct, simulatePrimaryFailure),
            cancellationToken: cancellationToken);
    }

    private async Task<RoutedChatResponse> ExecuteChatAsync(
        RoutedChatRequest request,
        CancellationToken cancellationToken,
        bool simulatePrimaryFailure = false)
    {
        var stopwatch = Stopwatch.StartNew();

        var decision = router.Route(request);

        var simulationMode = options.Value.SimulationMode;

        using var deadline =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        deadline.CancelAfter(
            TimeSpan.FromSeconds(
                options.Value.TotalTimeoutSeconds));

        var models = new List<ModelDefinition>
        {
            decision.SelectedModel
        };

        models.AddRange(decision.FallbackModels);

        try
        {
            for (var index = 0; index < models.Count; index++)
            {
                var model = models[index];

                deadline.Token.ThrowIfCancellationRequested();

                try
                {
                    logger.LogInformation(
                        "Executing model {Model}. " +
                        "Complexity {Complexity}. " +
                        "Strategy {Strategy}. Fallback {Fallback}",
                        model.Name,
                        decision.Complexity,
                        decision.Strategy,
                        index > 0);

                    string answer;

                    if (index > 0)
                    {
                        AiTelemetry.RecordFallback(
                            models[index - 1].ModelId,
                            model.ModelId,
                            simulationMode);
                    }

                    if (simulationMode)
                    {
                        if (simulatePrimaryFailure && index == 0)
                        {
                            throw new TimeoutException(
                                "Simulated primary model failure.");
                        }

                        answer =
                            $"Simulated response from {model.Name}";
                    }
                    else
                    {
                        answer = await ExecuteModelAsync(
                            model,
                            request.Message,
                            deadline.Token);
                    }

                    return new RoutedChatResponse(
                        answer,
                        decision.SelectedModel.Name,
                        model.Name,
                        decision.Complexity,
                        decision.Strategy,
                        index > 0,
                        decision.Reason,
                        stopwatch.ElapsedMilliseconds,
                        simulationMode);
                }
                catch (Exception ex) when (
                    !deadline.IsCancellationRequested &&
                    ex is not OperationCanceledException &&
                    index < models.Count - 1 &&
                    IsFallbackEligible(ex))
                {
                    logger.LogWarning(
                        "Model {Model} failed with {ExceptionType}. " +
                        "Switching to {FallbackModel}",
                        model.Name,
                        ex.GetType().Name,
                        models[index + 1].Name);
                }
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested &&
                  deadline.IsCancellationRequested)
        {
            throw new TimeoutException(
                "The overall model routing deadline expired.");
        }

        throw new InvalidOperationException(
            "No model execution completed.");
    }

    private async Task<string> ExecuteModelAsync(
        ModelDefinition model,
        string message,
        CancellationToken cancellationToken)
    {
        var invoker = registry.GetInvoker(model.Name);

        var request = ModelRequests.Text(model.ModelId, null, message, maxTokens: 1000);

        var response = await invoker.InvokeAsync(
            request,
            cancellationToken);

        return string.Join(
            "\n",
            (response.Output?.Message.Content ?? throw new InvalidOperationException("The model returned no message content."))
                .Where(x => !string.IsNullOrWhiteSpace(x.Text))
                .Select(x => x.Text));
    }

    private static bool IsFallbackEligible(Exception exception)
    {
        if (exception is AiBudgetExceededException or AiCapacityExceededException)
        {
            return false;
        }

        return exception is BrokenCircuitException
            or TimeoutRejectedException
            or TimeoutException
            || AiFailureClassifier.IsTransient(exception);
    }
}
