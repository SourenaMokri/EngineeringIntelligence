using System.Diagnostics;
using System.Net;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;
using IExceptionHandler = Microsoft.AspNetCore.Diagnostics.IExceptionHandler;

namespace EngineeringIntelligence.Api.Services;

public sealed class AiExceptionHandler : IExceptionHandler
{
    private readonly ILogger<AiExceptionHandler> _logger;
    private readonly IOptions<ProblemDetailsOptions> _problemDetailsOptions;

    public AiExceptionHandler(
        ILogger<AiExceptionHandler> logger,
        IOptions<ProblemDetailsOptions> problemDetailsOptions)
    {
        _logger = logger;
        _problemDetailsOptions = problemDetailsOptions;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (context.Response.HasStarted)
        {
            return false;
        }

        if (exception is OperationCanceledException &&
            context.RequestAborted.IsCancellationRequested)
        {
            return true;
        }

        if (exception is AiBudgetExceededException budget)
        {
            AiTelemetry.RecordBudgetRejection(budget.Simulated);
            context.Response.StatusCode = 429;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "ai_budget_exceeded",
                message = budget.Message,
                period = budget.Period,
                budgetUsd = budget.BudgetUsd,
                remainingUsd = budget.RemainingUsd,
                requestedCostUsd = budget.RequestedCostUsd
            }, cancellationToken);
            return true;
        }
        if (exception is AiCapacityExceededException)
        {
            context.Response.StatusCode = 429;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "ai_capacity_exceeded",
                message = "The AI service is currently busy."
            }, cancellationToken);
            return true;
        }

        var error = exception switch
        {
            RagValidationException validation => (400, "Invalid RAG request", validation.Message),
            EmbeddingVersionConflictException conflict => (409, "Embedding version conflict", conflict.Message),
            HybridSearchValidationException validation => (400, "Invalid hybrid search request", validation.Message),
            RetrievalUnavailableException => (503, "Search retrieval unavailable", "Search retrieval is unavailable."),
            KeywordSearchValidationException validation => (400, "Invalid keyword search request", validation.Message),
            InvalidMetadataException metadata => (400, "Invalid metadata", metadata.Message),
            DocumentConflictException => (409, "Document conflict", "The document ID is unavailable for this tenant."),
            BrokenCircuitException =>
                (503,
                 "AI service temporarily unavailable",
                 "The circuit breaker is open."),

            TimeoutRejectedException =>
                (504,
                 "AI request timed out",
                 "The AI service exceeded its time limit."),

            TimeoutException =>
                (504,
                 "AI request timed out",
                 "The AI service exceeded its time limit."),

            SimulatedAiException simulated =>
                ((int)simulated.StatusCode,
                 "Simulated AI failure",
                 simulated.Message),

            AiProviderException { Failure: AiProviderFailure.Throttled } =>
                (429,
                 "AI request throttled",
                 "Please try again later."),

            AiProviderException { Failure: AiProviderFailure.Validation } =>
                (400,
                 "Invalid AI request",
                 "The model rejected the request."),

            AiProviderException { Failure: AiProviderFailure.AccessDenied } =>
                (502,
                 "AI configuration error",
                 "The application cannot access the model."),

            AiProviderException { Failure: AiProviderFailure.Unavailable } =>
                (503,
                 "AI service unavailable",
                 "Please try again later."),

            AiProviderException { Failure: AiProviderFailure.InvalidResponse } =>
                (502,
                 "Invalid AI provider response",
                 "The model provider returned an invalid response."),

            AiProviderException =>
                (502,
                 "AI provider error",
                 "The model provider rejected the operation."),

            HttpRequestException =>
                (503,
                 "AI connection failure",
                 "Unable to reach the AI service."),

            _ =>
                (0, string.Empty, string.Empty)
        };

        var (status, title, detail) = error;

        if (status == 0)
        {
            return false;
        }

        _logger.LogError(
            "AI request failed. Type: {ExceptionType}, " +
            "Status: {Status}, TraceId: {TraceId}",
            exception.GetType().Name,
            status,
            Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier);

        context.Response.StatusCode = status;

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path
        };

        problem.Extensions["traceId"] =
            context.TraceIdentifier;
        _problemDetailsOptions.Value.CustomizeProblemDetails?.Invoke(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = problem
        });

        await context.Response.WriteAsJsonAsync(
            problem,
            cancellationToken);

        return true;
    }
}
