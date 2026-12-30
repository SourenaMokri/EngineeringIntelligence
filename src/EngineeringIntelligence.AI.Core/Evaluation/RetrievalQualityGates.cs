namespace EngineeringIntelligence.AI.Core;

public sealed class RetrievalQualityGates
{
    public const string SectionName = "RetrievalQualityGates";

    public double MinimumRecall { get; init; }
    public double MinimumMrr { get; init; }
    public double MinimumNdcg { get; init; }
    public double MaximumP95LatencyMs { get; init; }
    public double MaximumNdcgRegression { get; init; }

    public bool IsValid() => new[] { MinimumRecall, MinimumMrr, MinimumNdcg, MaximumNdcgRegression }
        .All(value => double.IsFinite(value) && value is >= 0 and <= 1)
        && double.IsFinite(MaximumP95LatencyMs) && MaximumP95LatencyMs > 0;
}

public sealed record RetrievalQualityGateResult(bool Passed, IReadOnlyList<string> Failures);
