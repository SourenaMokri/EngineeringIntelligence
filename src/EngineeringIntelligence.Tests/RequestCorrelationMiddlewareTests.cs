using System.Diagnostics;
using EngineeringIntelligence.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EngineeringIntelligence.Tests;

public sealed class RequestCorrelationMiddlewareTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("invalid id")]
    [InlineData("caller-id_123")]
    public async Task Invoke_SetsHeaderOnStartingAndKeepsTraceAndScope(string? supplied)
    {
        using var activity = new Activity("correlation").SetIdFormat(ActivityIdFormat.W3C).Start();
        var feature = new StartingResponseFeature();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(feature);
        context.TraceIdentifier = "server-request";
        if (supplied is not null) context.Request.Headers["X-Correlation-ID"] = supplied;
        var expected = supplied == "caller-id_123" ? supplied : activity.TraceId.ToString();
        var logger = new ScopeLogger();
        var middleware = new RequestCorrelationMiddleware(async request =>
        {
            Assert.False(logger.Disposed);
            request.Response.Headers.Clear();
            await feature.StartAsync();
        }, logger);

        await middleware.InvokeAsync(context);

        Assert.Equal(expected, context.Response.Headers["X-Correlation-ID"]);
        Assert.Equal(expected, logger.CorrelationId);
        Assert.Equal(expected, activity.GetTagItem("correlation.id"));
        Assert.True(logger.Disposed);
    }

    [Fact]
    public async Task Invoke_WithoutActivityFallsBackToRequestIdentifier()
    {
        var previous = Activity.Current;
        Activity.Current = null;
        try
        {
            var feature = new StartingResponseFeature();
            var context = new DefaultHttpContext();
            context.Features.Set<IHttpResponseFeature>(feature);
            context.TraceIdentifier = "fallback-id";
            var middleware = new RequestCorrelationMiddleware(_ => feature.StartAsync(), NullLogger<RequestCorrelationMiddleware>.Instance);
            await middleware.InvokeAsync(context);
            Assert.Equal("fallback-id", context.Response.Headers["X-Correlation-ID"]);
        }
        finally { Activity.Current = previous; }
    }

    private sealed class StartingResponseFeature : HttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _callbacks = [];
        public override void OnStarting(Func<object, Task> callback, object state) => _callbacks.Add((callback, state));
        public async Task StartAsync()
        {
            foreach (var entry in _callbacks.AsEnumerable().Reverse()) await entry.Callback(entry.State);
        }
    }

    private sealed class ScopeLogger : ILogger<RequestCorrelationMiddleware>, IDisposable
    {
        public string? CorrelationId { get; private set; }
        public bool Disposed { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            CorrelationId = ((IReadOnlyDictionary<string, object>)state)["CorrelationId"].ToString();
            return this;
        }
        public void Dispose() => Disposed = true;
        public bool IsEnabled(LogLevel logLevel) => false;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
    }
}
