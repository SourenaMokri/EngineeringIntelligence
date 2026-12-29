using System.Diagnostics;
using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Tests;

public sealed class AiMetricsTests
{
    [Fact]
    public void Metrics_RecordCallsFailuresAndMillisecondsWithoutDuplicatingUsage()
    {
        using var activity = new Activity("model-metrics").Start();
        var counts = new Dictionary<string, long>();
        var latencies = new List<double>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == AiTelemetry.Name) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            if (Activity.Current?.TraceId != activity.TraceId) return;
            counts[instrument.Name] = counts.GetValueOrDefault(instrument.Name) + value;
            if (instrument.Name.StartsWith("ai.model.", StringComparison.Ordinal))
                Assert.Contains(tags.ToArray(), tag => tag.Key == "model.id" && (string?)tag.Value == "model");
        });
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
        {
            if (Activity.Current?.TraceId == activity.TraceId && instrument.Name == "ai.model.latency")
            {
                Assert.Equal("ms", instrument.Unit);
                latencies.Add(value);
            }
        });
        listener.Start();
        new AiMetrics().RecordSuccess(new ChatResponse("not logged", "model", 10, 5, 15, 4, "end_turn"));
        new AiMetrics().RecordFailure("model", 6);
        Assert.Equal(2, counts["ai.model.calls"]);
        Assert.Equal(1, counts["ai.model.failures"]);
        Assert.Equal(new[] { 4d, 6d }, latencies);
        Assert.False(counts.ContainsKey("ai.tokens.input"));
        Assert.False(counts.ContainsKey("ai.tokens.output"));
    }
}
