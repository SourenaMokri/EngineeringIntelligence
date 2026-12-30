namespace EngineeringIntelligence.AI.Core;

public sealed record EvaluationSummary(
    double PrecisionAtK,
    double RecallAtK,
    double HitRateAtK,
    double MrrAtK,
    double NdcgAtK,
    double AverageLatencyMs,
    double P95LatencyMs);
