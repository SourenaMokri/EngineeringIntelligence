using System.Net;
using System.Text.Json;
using Amazon.Runtime;
using EngineeringIntelligence.AI.Bedrock;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace EngineeringIntelligence.Tests;

public sealed class AiExceptionHandlerTests
{
    public static TheoryData<Exception, int> HandledExceptions => new()
    {
        { new BrokenCircuitException(), 503 },
        { new TimeoutRejectedException(), 504 },
        { new TimeoutException(), 504 },
        { new SimulatedAiException(HttpStatusCode.TooManyRequests, "Throttled"), 429 },
        { new AmazonServiceException("Provider detail") { ErrorCode = "ThrottlingException" }, 429 },
        { new AmazonServiceException("Provider detail") { ErrorCode = "ValidationException" }, 400 },
        { new AmazonServiceException("Provider detail") { StatusCode = HttpStatusCode.Forbidden }, 502 },
        { new AmazonServiceException("Provider detail") { StatusCode = HttpStatusCode.ServiceUnavailable }, 503 },
        { new AmazonServiceException("Provider detail"), 502 },
        { new HttpRequestException("Connection detail"), 503 }
    };

    [Theory]
    [MemberData(nameof(HandledExceptions))]
    public async Task TryHandleAsync_KnownFailure_WritesProblemDetails(
        Exception exception,
        int expectedStatus)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext
        {
            RequestServices = services,
            TraceIdentifier = "test-trace"
        };
        context.Request.Path = "/api/ai/chat";
        using var body = new MemoryStream();
        context.Response.Body = body;

        var handled = await CreateHandler().TryHandleAsync(
            context, exception is AmazonServiceException aws ? BedrockExceptionMapper.Map(aws) : exception, CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(expectedStatus, context.Response.StatusCode);
        body.Position = 0;
        using var problem = await JsonDocument.ParseAsync(body);
        Assert.Equal(expectedStatus, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("test-trace", problem.RootElement.GetProperty("traceId").GetString());
        Assert.Equal("/api/ai/chat", problem.RootElement.GetProperty("instance").GetString());
        Assert.DoesNotContain("Provider detail", problem.RootElement.GetRawText());
    }

    [Fact]
    public async Task TryHandleAsync_UnknownFailure_ReturnsFalse()
    {
        var handled = await CreateHandler().TryHandleAsync(
            new DefaultHttpContext(), new InvalidOperationException(), CancellationToken.None);

        Assert.False(handled);
    }

    [Fact]
    public async Task TryHandleAsync_AbortedRequest_DoesNotWriteResponse()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new DefaultHttpContext { RequestAborted = cancellation.Token };
        using var body = new MemoryStream();
        context.Response.Body = body;

        var handled = await CreateHandler().TryHandleAsync(
            context, new OperationCanceledException(), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(0, body.Length);
    }

    private static AiExceptionHandler CreateHandler() =>
        new(NullLogger<AiExceptionHandler>.Instance, Options.Create(new ProblemDetailsOptions()));
}
