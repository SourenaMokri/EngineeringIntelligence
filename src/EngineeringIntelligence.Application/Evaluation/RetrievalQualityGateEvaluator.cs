using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public static class RetrievalQualityGateEvaluator
{
    public static void ValidateBaseline(EvaluationReport baseline, string strategy, int topK,
        string fingerprint, int queryCount, string? datasetId, string? datasetVersion, int candidateCount = 20)
    {
        if (baseline.SchemaVersion != 1 || baseline.EvaluationUnit != "document"
            || !string.Equals(baseline.Strategy, strategy, StringComparison.OrdinalIgnoreCase)
            || baseline.TopK != topK || baseline.TotalQueries != queryCount || baseline.CandidateCount != candidateCount
            || baseline.DatasetFingerprint != fingerprint || baseline.DatasetId != datasetId
            || baseline.DatasetVersion != datasetVersion || baseline.Summary is null
            || !double.IsFinite(baseline.Summary.NdcgAtK) || baseline.Summary.NdcgAtK is < 0 or > 1)
            throw new ArgumentException("Baseline is incompatible with the strategy, K, dataset, labels or report version.");
    }

    public static RetrievalQualityGateResult Evaluate(EvaluationReport report, RetrievalQualityGates gates,
        EvaluationReport? baseline = null)
    {
        if (!gates.IsValid()) throw new ArgumentException("Invalid retrieval quality gates.");
        if (baseline is not null)
            ValidateBaseline(baseline, report.Strategy, report.TopK, report.DatasetFingerprint,
                report.TotalQueries, report.DatasetId, report.DatasetVersion, report.CandidateCount);
        var failures = new List<string>();
        if (report.Summary.RecallAtK < gates.MinimumRecall) failures.Add("MinimumRecall");
        if (report.Summary.MrrAtK < gates.MinimumMrr) failures.Add("MinimumMrr");
        if (report.Summary.NdcgAtK < gates.MinimumNdcg) failures.Add("MinimumNdcg");
        if (report.Summary.P95LatencyMs > gates.MaximumP95LatencyMs) failures.Add("MaximumP95LatencyMs");
        if (baseline is not null && baseline.Summary.NdcgAtK - report.Summary.NdcgAtK - gates.MaximumNdcgRegression > 1e-12)
            failures.Add("MaximumNdcgRegression");
        return new RetrievalQualityGateResult(failures.Count == 0, failures);
    }
}
