using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace EngineeringIntelligence.Infrastructure;

public static class ObservabilityRegistration
{
    public static IHostApplicationBuilder AddObservability(this IHostApplicationBuilder builder)
    {
        const string serviceName = "engineering-intelligence-api";
        void ConfigureExporter(OtlpExporterOptions options, string signal)
        {
            // Explicit environment settings retain precedence over the local default.
            if (string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_PROTOCOL"]))
                options.Protocol = OtlpExportProtocol.HttpProtobuf;
            if (string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
                options.Endpoint = new Uri(options.Protocol == OtlpExportProtocol.HttpProtobuf
                    ? $"http://localhost:4318/v1/{signal}" : "http://localhost:4317");
        }
        builder.Logging.AddOpenTelemetry(options =>
        {
            options.SetResourceBuilder(
                ResourceBuilder.CreateDefault()
                    .AddService(serviceName));

            options.IncludeFormattedMessage = true;
            options.IncludeScopes = true;
            options.ParseStateValues = true;

            options.AddOtlpExporter(o => ConfigureExporter(o, "logs"));
        });

        builder.Services
            .AddOpenTelemetry()
            .ConfigureResource(resource =>
                resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSource(AiTelemetry.Name)
                    .AddSource(RetrievalTelemetry.SourceName)
                    .AddOtlpExporter(o => ConfigureExporter(o, "traces"));
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(AiTelemetry.Name)
                    .AddMeter(RetrievalTelemetry.SourceName)
                    .AddMeter(AiCapacityMetrics.MeterName)
                    .AddView("ai.cache.similarity", new ExplicitBucketHistogramConfiguration
                    {
                        Boundaries = [-1, 0, .5, .8, .85, .9, .92, .95, .97, .99, 1]
                    })
                    .AddView(
                        "ai.operation.duration",
                        new ExplicitBucketHistogramConfiguration
                        {
                            Boundaries =
                            [
                                0.05, 0.1, 0.25, 0.5,
                        1, 2, 5, 10, 30, 60
                            ]
                        })
                    .AddOtlpExporter(o => ConfigureExporter(o, "metrics"));
            });

        return builder;
    }
}
