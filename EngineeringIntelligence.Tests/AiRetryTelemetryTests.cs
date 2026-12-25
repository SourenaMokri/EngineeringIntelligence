using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class AiRetryTelemetryTests
{
    [Fact]
    public async Task ScheduledRetries_RecordOneMeasurementAndEventEach()
    {
        var modelId = Guid.NewGuid().ToString();
        var measurements = new List<(long Count, bool Simulated)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == AiTelemetry.Name && instrument.Name == "ai.retries")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            string? recordedModel = null;
            var simulated = false;
            foreach (var tag in tags)
            {
                if (tag.Key == "model_id") recordedModel = tag.Value as string;
                if (tag.Key == "simulated") simulated = tag.Value is true;
            }

            if (recordedModel == modelId)
                measurements.Add((value, simulated));
        });
        listener.Start();
        using var activity = new Activity("retry-test").Start();
        var pipeline = new AiResiliencePipeline(
            Options.Create(new AiResilienceOptions { BaseDelayMilliseconds = 1 }),
            NullLogger<AiResiliencePipeline>.Instance);
        var calls = 0;

        var result = await pipeline.ExecuteAsync(
            _ => ++calls < 3
                ? Task.FromException<string>(new SimulatedAiException(HttpStatusCode.TooManyRequests, "throttled"))
                : Task.FromResult("success"),
            CancellationToken.None, modelId: modelId, simulated: true);

        Assert.Equal("success", result);
        Assert.Equal(3, calls);
        Assert.Equal(2, measurements.Count);
        Assert.All(measurements, measurement =>
        {
            Assert.Equal(1, measurement.Count);
            Assert.True(measurement.Simulated);
        });
        var retryEvents = activity.Events.Where(x => x.Name == "ai.retry").ToArray();
        Assert.Equal(2, retryEvents.Length);
        Assert.Equal(new[] { 1, 2 }, retryEvents.Select(x => (int)x.Tags.Single(t => t.Key == "retry.attempt").Value!));
        Assert.All(retryEvents, retryEvent =>
            Assert.Equal(modelId, retryEvent.Tags.Single(x => x.Key == "model_id").Value));
    }
}
