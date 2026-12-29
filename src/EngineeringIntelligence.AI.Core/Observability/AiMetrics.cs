using System.Diagnostics;

namespace EngineeringIntelligence.AI.Core;

public sealed class AiMetrics
{
    // Token/cost measurements remain owned by AiUsageLedger. These instruments
    // describe physical provider attempts, including retries and fallbacks.
    public void RecordSuccess(ChatResponse response)
        => RecordSuccess(response.ModelId, response.LatencyMs);

    public void RecordSuccess(string modelId, double latencyMs, bool simulated = false)
        => RecordAttempt(modelId, latencyMs, failed: false, simulated);

    public void RecordFailure(string modelId, double latencyMs, bool simulated = false)
        => RecordAttempt(modelId, latencyMs, failed: true, simulated);

    internal void RecordCancellation(string modelId, double latencyMs, bool simulated)
        => RecordAttempt(modelId, latencyMs, failed: false, simulated);

    private static void RecordAttempt(string modelId, double latencyMs, bool failed, bool simulated)
    {
        var tags = new TagList { { "model.id", modelId }, { "simulated", simulated } };
        AiTelemetry.ModelCalls.Add(1, tags);
        if (failed) AiTelemetry.ModelFailures.Add(1, tags);
        AiTelemetry.ModelLatency.Record(latencyMs, tags);
    }
}
