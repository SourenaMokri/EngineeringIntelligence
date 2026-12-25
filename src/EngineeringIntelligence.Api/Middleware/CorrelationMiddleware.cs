using System.Diagnostics;

namespace EngineeringIntelligence.Api;

public static class CorrelationMiddleware
{
    public static void UseCorrelation(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var supplied = context.Request.Headers["X-Correlation-ID"].ToString();
            var correlationId = supplied.Length is > 0 and <= 128 &&
                supplied.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
                ? supplied : context.TraceIdentifier;
            context.Response.Headers["X-Correlation-ID"] = correlationId;
            Activity.Current?.SetTag("correlation.id", correlationId);
            using var scope = app.Logger.BeginScope(new Dictionary<string, object>
            {
                ["CorrelationId"] = correlationId
            });
            await next(context);
        });
    }
}
