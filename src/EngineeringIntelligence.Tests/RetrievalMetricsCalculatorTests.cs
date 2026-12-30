using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Api.Contracts;
using EngineeringIntelligence.Api.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Tests;

public sealed class RetrievalMetricsCalculatorTests
{
    [Fact]
    public void PerfectRanking_ReturnsPerfectMetrics()
    {
        var result = RetrievalMetricsCalculator.Calculate(["a", "b"], [new("a", 3), new("b", 1)], 2);
        Assert.Equal(new RetrievalMetrics(1, 1, 1, 1, 1), result);
    }

    [Fact]
    public void MixedRanking_UsesGradedGainsAndFirstRelevantRank()
    {
        var result = RetrievalMetricsCalculator.Calculate(["unknown", "b", "a"],
            [new("a", 3), new("b", 1), new("c", 2), new("irrelevant", 0)], 3);
        Assert.Equal(2d / 3, result.Precision, 12);
        Assert.Equal(2d / 3, result.Recall, 12);
        Assert.Equal(1, result.Hit);
        Assert.Equal(0.5, result.ReciprocalRank);
        var expectedDcg = 1 / Math.Log2(3) + 7d / 2;
        var expectedIdealDcg = 7 + 3 / Math.Log2(3) + 1d / 2;
        Assert.Equal(expectedDcg / expectedIdealDcg, result.Ndcg, 12);
    }

    [Fact]
    public void FewerResults_PrecisionStillUsesTopK()
    {
        var result = RetrievalMetricsCalculator.Calculate(["a"], [new("a", 1)], 4);
        Assert.Equal(new RetrievalMetrics(0.25, 1, 1, 1, 1), result);
    }

    [Fact]
    public void EmptyOrNonRelevantResults_ReturnZeroMetrics()
    {
        var expected = new RetrievalMetrics(0, 0, 0, 0, 0);
        Assert.Equal(expected, RetrievalMetricsCalculator.Calculate([], [new("a", 1)], 2));
        Assert.Equal(expected, RetrievalMetricsCalculator.Calculate(["b"], [new("a", 1), new("b", 0)], 2));
    }

    [Fact]
    public void OnlyTopKResultsContribute()
    {
        var result = RetrievalMetricsCalculator.Calculate(["a", "b", "c"], [new("a", 2)], 1);
        Assert.Equal(new RetrievalMetrics(1, 1, 1, 1, 1), result);
    }

    [Fact]
    public void DocumentIdsUseOrdinalComparison()
    {
        var result = RetrievalMetricsCalculator.Calculate(["A", "a"], [new("a", 1)], 2);
        Assert.Equal(new RetrievalMetrics(0.5, 1, 1, 0.5, 1 / Math.Log2(3)), result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveTopK_IsRejected(int topK)
        => Assert.Throws<ArgumentOutOfRangeException>(() =>
            RetrievalMetricsCalculator.Calculate([], [new("a", 1)], topK));

    [Fact]
    public void NullCollections_AreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => RetrievalMetricsCalculator.Calculate(null!, [], 1));
        Assert.Throws<ArgumentNullException>(() => RetrievalMetricsCalculator.Calculate([], null!, 1));
    }

    [Fact]
    public void InvalidJudgments_AreRejected()
    {
        RelevantDocument[][] invalid =
        [[], [new("a", 0)], [new("", 1)], [new("a", -1)], [new("a", 4)],
            [new("a", 1), new("a", 2)], [null!]];
        foreach (var judgments in invalid)
            Assert.Throws<ArgumentException>(() => RetrievalMetricsCalculator.Calculate([], judgments, 2));
    }

    [Fact]
    public void InvalidRetrievedIds_AreRejected()
    {
        string[][] invalid = [[" "], [null!], ["a", "a"], ["a", "b", "a"]];
        foreach (var retrieved in invalid)
            Assert.Throws<ArgumentException>(() =>
                RetrievalMetricsCalculator.Calculate(retrieved, [new("a", 1)], 2));
    }

    [Fact]
    public void IncorrectOrderWithFullRecall_ReducesNdcgButPreservesRecall()
    {
        var report = RetrievalMetricsCalculator.Calculate(["b", "a"], [new("a", 3), new("b", 1)], 2);
        Assert.Equal(1, report.Recall);
        Assert.Equal(1, report.Precision);
        Assert.InRange(report.Ndcg, 0.1, 0.99);
    }

    [Fact]
    public void Controller_ReturnsCalculatedMetrics()
    {
        var result = new RetrievalEvaluationController(null!, null!, Options.Create(new RetrievalEvaluationOptions())).CalculateMetrics(
            new CalculateMetricsRequest(1, ["a"], [new("a", 3)]));
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(new RetrievalMetrics(1, 1, 1, 1, 1), ok.Value);
    }

    [Fact]
    public void Controller_ReturnsBadRequestForInvalidInput()
    {
        var result = new RetrievalEvaluationController(null!, null!, Options.Create(new RetrievalEvaluationOptions())).CalculateMetrics(
            new CalculateMetricsRequest(0, [], [new("a", 1)]));
        Assert.IsType<BadRequestObjectResult>(result.Result);
    }
}
