using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Tests;

public sealed class RetrievalMetricFormulaTests
{
    [Fact]
    public void Precision_UsesKInsteadOfReturnedCount()
    {
        var metrics = RetrievalMetricsCalculator.Calculate(["doc-001", "unknown", "doc-004"],
            [new("doc-001", 3), new("doc-004", 1)], 4);
        Assert.Equal(0.5, metrics.Precision);
    }

    [Fact]
    public void Recall_UsesAllPositiveGroundTruthLabels()
    {
        var metrics = RetrievalMetricsCalculator.Calculate(["doc-001", "doc-004"],
            [new("doc-001", 3), new("doc-004", 1), new("doc-006", 2), new("doc-002", 0)], 3);
        Assert.Equal(2d / 3, metrics.Recall, 12);
    }

    [Fact]
    public void Hit_IsBinaryAndDoesNotCountZeroGradeOrUnknownDocuments()
    {
        RelevantDocument[] labels = [new("doc-001", 3), new("doc-002", 0)];
        Assert.Equal(0, RetrievalMetricsCalculator.Calculate(["unknown", "doc-002"], labels, 2).Hit);
        Assert.Equal(1, RetrievalMetricsCalculator.Calculate(["doc-002", "doc-001"], labels, 2).Hit);
    }

    [Fact]
    public void ReciprocalRank_UsesTheFirstPositiveJudgmentWithinK()
    {
        RelevantDocument[] labels = [new("doc-001", 3), new("doc-002", 0)];
        string[] retrieved = ["unknown", "doc-002", "doc-001"];
        Assert.Equal(1d / 3, RetrievalMetricsCalculator.Calculate(retrieved, labels, 3).ReciprocalRank, 12);
        Assert.Equal(0, RetrievalMetricsCalculator.Calculate(retrieved, labels, 2).ReciprocalRank);
    }

    [Fact]
    public void Ndcg_PenalizesReversedGradedRankingAgainstAllGroundTruthGrades()
    {
        var metrics = RetrievalMetricsCalculator.Calculate(["doc-001", "doc-004"],
            [new("doc-001", 1), new("doc-004", 3), new("doc-006", 0)], 2);
        // Independently calculated DCG=5.416508275, IDCG=7.630929754.
        Assert.Equal(0.7098097413968655, metrics.Ndcg, 12);
    }
}
