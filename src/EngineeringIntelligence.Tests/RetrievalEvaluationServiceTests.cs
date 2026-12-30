using System.Diagnostics;
using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class RetrievalEvaluationServiceTests
{
    private static readonly EvaluationQuery[] Queries =
    [new("q1", "first question", [new("a", 3), new("b", 1)]),
        new("q2", "second question", [new("a", 3)]),
        new("q3", "third question", [new("a", 3), new("b", 1)])];

    private static RetrievalEvaluationService Create(params IRetrievalStrategy[] strategies)
        => new(strategies, Options.Create(new RetrievalEvaluationOptions()));

    [Fact]
    public async Task Evaluation_AggregatesMetricsAndIncludesExpectedAndMissingIds()
    {
        var fake = new FakeStrategy("semantic", query => query switch
        {
            "first question" => ["unknown", "a"],
            "second question" => ["unknown"],
            _ => ["a", "b", "ignored"]
        });
        var report = await Create(fake).EvaluateAsync(new("SEMANTIC", 2, Queries), default);
        Assert.Equal("semantic", report.Strategy);
        Assert.Equal(3, report.TotalQueries);
        Assert.Equal(0.5, report.Summary.MrrAtK, 12);
        Assert.Equal(2d / 3, report.Summary.HitRateAtK, 12);
        Assert.Equal(0.5, report.Summary.RecallAtK, 12);
        Assert.Equal(new[] { "b" }, report.Results[0].MissingDocumentIds);
        Assert.Equal(new[] { "a", "b" }, report.Results[0].ExpectedDocumentIds);
        Assert.Equal(new[] { "a" }, report.Results[0].MatchedDocumentIds);
        Assert.Equal(1, report.Results[0].RelevantResultCount);
        Assert.Equal(new[] { new RelevantDocument("unknown", 0), new RelevantDocument("a", 3) },
            report.Results[0].RetrievedRelevanceGrades);
        Assert.Equal(Queries[0].RelevantDocuments, report.Results[0].RelevanceJudgments);
        Assert.Equal(new[] { "a", "b" }, report.Results[2].RetrievedDocumentIds);
        Assert.All(report.Results, result => Assert.True(result.LatencyMs >= 0));
        Assert.Equal(report.Results.Max(result => result.LatencyMs), report.Summary.P95LatencyMs);
        Assert.Equal(report.Results.Average(result => result.LatencyMs), report.Summary.AverageLatencyMs);
        Assert.Equal("document", report.EvaluationUnit);
        Assert.NotEmpty(report.DatasetFingerprint);
        Assert.NotNull(report.QualityGates);
    }

    [Fact]
    public async Task Evaluation_GroupsDocumentOccurrencesBeforeCutoff()
    {
        var report = await Create(new FakeStrategy("fake", _ => ["a", "a", "b"]))
            .EvaluateAsync(new("fake", 2, [Queries[0]]), default);
        Assert.Equal(new[] { "a", "b" }, report.Results[0].RetrievedDocumentIds);
    }

    [Fact]
    public async Task Diagnostics_ExplainEmptyRetrievalWithoutHidingMissingJudgments()
    {
        var report = await Create(new FakeStrategy("fake", _ => []))
            .EvaluateAsync(new("fake", 2, [Queries[0]]), default);
        var result = Assert.Single(report.Results);
        Assert.Equal("first question", result.Query);
        Assert.Empty(result.RetrievedDocumentIds);
        Assert.Empty(result.MatchedDocumentIds);
        Assert.Equal(0, result.RelevantResultCount);
        Assert.Equal(new[] { "a", "b" }, result.MissingDocumentIds);
        Assert.Equal(Queries[0].RelevantDocuments, result.RelevanceJudgments);
    }

    [Fact]
    public async Task Diagnostics_ExposeCaseMismatchWithoutChangingIdentityRules()
    {
        var report = await Create(new FakeStrategy("fake", _ => ["doc-001"]))
            .EvaluateAsync(new("fake", 1, [new("q", "connection pools", [new("DOC-001", 3)])]), default);
        var result = Assert.Single(report.Results);
        Assert.Equal(new[] { "doc-001" }, result.RetrievedDocumentIds);
        Assert.Equal(new[] { "DOC-001" }, result.ExpectedDocumentIds);
        Assert.Equal(new[] { "DOC-001" }, result.MissingDocumentIds);
        Assert.Empty(result.MatchedDocumentIds);
        Assert.Equal(0, result.RelevantResultCount);
        Assert.Equal(0, result.Metrics.Ndcg);
    }

    [Fact]
    public async Task Validation_RejectsAllInvalidQueriesBeforeFirstRetrieval()
    {
        var fake = new FakeStrategy("fake", _ => ["a"]);
        var invalid = Queries.Append(new EvaluationQuery("bad", "question", [new("a", 4)])).ToArray();
        await Assert.ThrowsAsync<ArgumentException>(() => Create(fake).EvaluateAsync(new("fake", 2, invalid), default));
        Assert.Equal(0, fake.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public async Task Evaluation_RejectsOutOfBoundsTopK(int topK)
        => await Assert.ThrowsAsync<ArgumentException>(() =>
            Create(new FakeStrategy("fake", _ => [])).EvaluateAsync(new("fake", topK, Queries), default));

    [Fact]
    public async Task Evaluation_RejectsEmptyQueriesDuplicateQueryIdsAndUnknownStrategy()
    {
        var service = Create(new FakeStrategy("fake", _ => []));
        await Assert.ThrowsAsync<ArgumentException>(() => service.EvaluateAsync(new("fake", 2, []), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.EvaluateAsync(new("fake", 2, [Queries[0], Queries[0]]), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.EvaluateAsync(new("unknown", 2, Queries), default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.EvaluateAsync(new("fake", 2,
            Enumerable.Range(0, 21).Select(i => Queries[0] with { QueryId = i.ToString() }).ToArray()), default));
    }

    [Fact]
    public async Task InfrastructureFailures_PropagateWithoutReturningAQualityReport()
    {
        var service = Create(new FakeStrategy("fake", _ => throw new HttpRequestException("unavailable")));
        await Assert.ThrowsAsync<HttpRequestException>(() => service.EvaluateAsync(new("fake", 2, Queries), default));
    }

    [Fact]
    public async Task Cancellation_StopsRemainingQueries()
    {
        using var cancellation = new CancellationTokenSource();
        var fake = new FakeStrategy("fake", _ => { cancellation.Cancel(); return ["a"]; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Create(fake).EvaluateAsync(new("fake", 2, Queries), cancellation.Token));
        Assert.Equal(1, fake.Calls);
    }

    [Fact]
    public async Task Benchmark_DeduplicatesNamesAndSortsByNdcg()
    {
        var bad = new FakeStrategy("bad", _ => ["unknown"]);
        var good = new FakeStrategy("good", _ => ["a", "b"]);
        var reports = await Create(bad, good).BenchmarkAsync(new(["bad", "good", "GOOD"], 2, Queries), default);
        Assert.Equal(new[] { "good", "bad" }, reports.Select(report => report.Strategy));
        Assert.Equal(3, good.Calls);
        Assert.Equal(3, bad.Calls);
        await Assert.ThrowsAsync<ArgumentException>(() => Create(good).BenchmarkAsync(
            new(["good", "unknown"], 2, Queries), default));
        Assert.Equal(3, good.Calls);
    }

    [Fact]
    public async Task Benchmark_RejectsExcessStrategiesBeforeRetrieval()
    {
        var fake = new FakeStrategy("fake", _ => ["a"]);
        await Assert.ThrowsAsync<ArgumentException>(() => Create(fake).BenchmarkAsync(
            new(["fake", "fake", "fake", "fake", "fake"], 2, Queries), default));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void Percentile_UsesNearestRank()
    {
        Assert.Equal(19, EvaluationStatistics.Percentile(Enumerable.Range(1, 20).Select(x => (double)x), 0.95));
        Assert.Equal(8, EvaluationStatistics.Percentile([8], 0.95));
        Assert.Throws<ArgumentException>(() => EvaluationStatistics.Percentile([], 0.95));
    }

    [Fact]
    public void QualityGates_ReportEachFailedThreshold()
    {
        var report = Report(new(0.1, 0.1, 0.1, 0.1, 0.1, 100, 50000));
        var result = RetrievalQualityGateEvaluator.Evaluate(report, new RetrievalEvaluationOptions().QualityGates);
        Assert.False(result.Passed);
        Assert.Equal(new[] { "MinimumRecall", "MinimumMrr", "MinimumNdcg", "MaximumP95LatencyMs" }, result.Failures);
    }

    [Fact]
    public void Baseline_RegressionIsDetectedAndIncompatibleVersionsAreRejected()
    {
        var baseline = Report(new(1, 1, 1, 1, 1, 10, 10));
        var current = baseline with { Summary = baseline.Summary with { NdcgAtK = 0.8 } };
        var gates = new RetrievalEvaluationOptions().QualityGates;
        var result = RetrievalQualityGateEvaluator.Evaluate(current, gates, baseline);
        Assert.Contains("MaximumNdcgRegression", result.Failures);
        var boundary = baseline with { Summary = baseline.Summary with { NdcgAtK = 0.97 } };
        Assert.True(RetrievalQualityGateEvaluator.Evaluate(boundary, gates, baseline).Passed);
        EvaluationReport[] incompatible =
        [baseline with { TopK = 1 }, baseline with { Strategy = "keyword" },
            baseline with { DatasetFingerprint = "changed-labels" }, baseline with { DatasetVersion = "2" },
            baseline with { SchemaVersion = 2 }, baseline with { EvaluationUnit = "chunk" },
            baseline with { CandidateCount = 10 }];
        foreach (var other in incompatible)
            Assert.Throws<ArgumentException>(() => RetrievalQualityGateEvaluator.Evaluate(current, gates, other));
    }

    [Fact]
    public async Task BaselineMismatch_IsRejectedBeforeAnyProviderCalls()
    {
        var fake = new FakeStrategy("semantic", _ => ["a"]);
        await Assert.ThrowsAsync<ArgumentException>(() => Create(fake).EvaluateAsync(
            new("semantic", 2, Queries, Baseline: Report(new(1, 1, 1, 1, 1, 1, 1))), default));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task Telemetry_RecordsQualityAndNoQuestionOrDocumentLabels()
    {
        using var parent = new Activity("evaluation-test").Start();
        var measurements = new List<string>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meter) =>
        {
            if (instrument.Meter.Name == RetrievalTelemetry.SourceName) meter.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            if (Activity.Current?.TraceId != parent.TraceId) return;
            measurements.Add(instrument.Name);
            foreach (var tag in tags) Assert.Contains(tag.Key, new[] { "strategy", "status" });
        });
        listener.Start();
        await Create(new FakeStrategy("fake", _ => ["a"]))
            .EvaluateAsync(new("fake", 2, Queries), default);
        Assert.Contains("ai.retrieval.evaluation.duration", measurements);
        Assert.Contains("ai.retrieval.evaluation.ndcg", measurements);
    }

    private static EvaluationReport Report(EvaluationSummary summary) =>
        new("semantic", 2, 3, summary, []) { DatasetFingerprint = "fingerprint", DatasetId = "dataset", DatasetVersion = "1" };

    private sealed class FakeStrategy(string name, Func<string, IReadOnlyList<string>> search) : IRetrievalStrategy
    {
        public string Name => name;
        public int Calls { get; private set; }
        public Task<IReadOnlyList<string>> SearchAsync(string query, int topK, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(search(query));
        }
    }
}
