using Amazon.Runtime;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Polly.CircuitBreaker;
using Polly.Timeout;
using System.Net;
using IExceptionHandler = Microsoft.AspNetCore.Diagnostics.IExceptionHandler;

namespace EngineeringIntelligence.Api.Services;

public sealed class AiExceptionHandler : IExceptionHandler
{
    private readonly ILogger<AiExceptionHandler> _logger;

    public AiExceptionHandler(
        ILogger<AiExceptionHandler> logger)
    {
        _logger = logger;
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

        var error = exception switch
        {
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

            AmazonServiceException aws
                when aws.ErrorCode == "ThrottlingException" =>
                (429,
                 "AI request throttled",
                 "Please try again later."),

            AmazonServiceException aws
                when aws.ErrorCode == "ValidationException" =>
                (400,
                 "Invalid AI request",
                 "The model rejected the request."),

            AmazonServiceException aws
                when aws.StatusCode == HttpStatusCode.Forbidden =>
                (502,
                 "AI configuration error",
                 "The application cannot access the model."),

            AmazonServiceException aws
                when AiFailureClassifier.IsTransient(aws) =>
                (503,
                 "AI service unavailable",
                 "Please try again later."),

            AmazonServiceException =>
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
            context.TraceIdentifier);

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

        await context.Response.WriteAsJsonAsync(
            problem,
            cancellationToken);

        return true;
    }
}
