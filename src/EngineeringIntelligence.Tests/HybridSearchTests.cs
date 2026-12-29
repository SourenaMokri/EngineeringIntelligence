using System.Diagnostics;
using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class HybridSearchTests
{
    [Fact]
    public async Task Telemetry_EmitsRequiredSpansAndLowCardinalityMetricsWithoutInputText()
    {
        var metrics = new List<string>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == AiTelemetry.Name && instrument.Name.StartsWith("ai.hybrid.search.", StringComparison.Ordinal)) listener.EnableMeasurementEvents(instrument);
        };
        meter.SetMeasurementEventCallback<long>((instrument, _, tags, _) =>
        {
            Assert.All(tags.ToArray(), tag => Assert.Contains(tag.Key, new[] { "retriever", "reason", "status" }));
            metrics.Add(instrument.Name);
        });
        meter.SetMeasurementEventCallback<double>((instrument, _, _, _) => metrics.Add(instrument.Name));
        meter.Start();
        var spans = new List<Activity>();
        using var traces = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AiTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = span => { if (span.OperationName.StartsWith("search.hybrid", StringComparison.Ordinal)) spans.Add(span); }
        };
        ActivitySource.AddActivityListener(traces);
        var semantic = new Semantic { Handler = (_, _, _, _) => throw new RetrievalUnavailableException("private detail") };
        await Service(semantic, new Keyword()).SearchAsync(new HybridSearchRequest("private query", Filters: new MetadataFilter(Service: "private service")), CancellationToken.None);
        Assert.Equal(new[] { "search.hybrid", "search.hybrid.fusion", "search.hybrid.keyword", "search.hybrid.semantic" }, spans.Select(span => span.OperationName).Order(StringComparer.Ordinal));
        Assert.Contains("ai.hybrid.search.duration", metrics);
        Assert.Contains("ai.hybrid.search.retrieval.failures", metrics);
        Assert.Contains("ai.hybrid.search.partial.responses", metrics);
        Assert.Equal(2, metrics.Count(name => name == "ai.hybrid.search.candidates"));
        Assert.Contains("ai.hybrid.search.overlapping.candidates", metrics);
        Assert.All(spans, span => Assert.DoesNotContain(span.TagObjects, tag => tag.Value?.ToString()?.Contains("private", StringComparison.Ordinal) == true));
    }

    private static SearchCandidate Candidate(string id, double score = 1) => new(id, id, "content-" + id, score);

    [Fact]
    public void Fusion_UsesRanksDeduplicatesAndReportsContributions()
    {
        var fusion = new ReciprocalRankFusionService(Options.Create(new HybridSearchOptions()));
        var results = fusion.Fuse([Candidate("s", 100000), Candidate("s", 2), Candidate("shared", -10)],
            [Candidate("shared", 99999), Candidate("k", 0.0001)], 5, true);
        Assert.Equal(3, results.Count);
        Assert.Equal("shared", results[0].ChunkId);
        Assert.Equal(1d / 62 + 1d / 61, results[0].FusionScore, 12);
        Assert.Equal(2, results[0].Diagnostics!.SemanticRank);
        Assert.Equal(1, results[0].Diagnostics!.KeywordRank);
        Assert.Equal(-10d, results[0].Diagnostics!.SemanticScore);
        Assert.Equal(1d / 62, results[0].Diagnostics!.SemanticContribution, 12);
        Assert.Equal(1d / 61, results[0].Diagnostics!.KeywordContribution, 12);
        Assert.All(fusion.Fuse([Candidate("a")], [], 1, false), result => Assert.Null(result.Diagnostics));
    }

    [Fact]
    public void Fusion_AppliesWeightsLimitsAndOrdinalTieBreaking()
    {
        var ties = new ReciprocalRankFusionService(Options.Create(new HybridSearchOptions()));
        Assert.Equal("a", Assert.Single(ties.Fuse([Candidate("z")], [Candidate("a")], 1, false)).ChunkId);
        var weighted = new ReciprocalRankFusionService(Options.Create(new HybridSearchOptions { SemanticWeight = 2 }));
        Assert.Equal("z", Assert.Single(weighted.Fuse([Candidate("z", -100)], [Candidate("a", 100000)], 1, false)).ChunkId);
        Assert.Empty(ties.Fuse([], [], 5, true));
    }

    [Fact]
    public async Task Search_StartsBothBranchesAndReportsOverlap()
    {
        var s = new TaskCompletionSource<IReadOnlyList<SearchCandidate>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var k = new TaskCompletionSource<IReadOnlyList<SearchCandidate>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var semantic = new Semantic { Handler = (_, _, _, _) => s.Task };
        var keyword = new Keyword { Handler = (_, _, _, _) => k.Task };
        var filters = new MetadataFilter(Service: "payment-service");
        var search = Service(semantic, keyword).SearchAsync(new HybridSearchRequest("query", Filters: filters, IncludeDiagnostics: true), CancellationToken.None);
        Assert.Equal(1, semantic.Calls);
        Assert.Equal(1, keyword.Calls);
        Assert.Equal(20, semantic.CandidateK);
        Assert.Same(filters, semantic.Filters);
        Assert.Same(filters, keyword.Filters);
        Assert.False(search.IsCompleted);
        s.SetResult([Candidate("shared"), Candidate("s")]);
        k.SetResult([Candidate("shared"), Candidate("k")]);
        var response = await search;
        Assert.False(response.IsPartial);
        Assert.Empty(response.FailedRetrievers);
        Assert.Equal(3, response.Diagnostics!.UniqueCandidates);
        Assert.Equal(1, response.Diagnostics.OverlappingCandidates);
        Assert.Equal(20, response.Diagnostics.CandidateK);
        Assert.Equal(3, response.Results.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PartialFailure_ReturnsOnlySuccessfulBranch(bool semanticFails)
    {
        Task<IReadOnlyList<SearchCandidate>> Failing(string _, int __, MetadataFilter? ___, CancellationToken ____) => throw new RetrievalUnavailableException("unavailable");
        var semantic = new Semantic();
        var keyword = new Keyword();
        if (semanticFails) semantic.Handler = Failing; else keyword.Handler = Failing;
        var response = await Service(semantic, keyword).SearchAsync(new HybridSearchRequest("query"), CancellationToken.None);
        Assert.True(response.IsPartial);
        Assert.Equal(semanticFails ? "semantic" : "keyword", Assert.Single(response.FailedRetrievers));
        Assert.Single(response.Results);
        Assert.Null(response.Diagnostics);
        Assert.Null(response.Results[0].Diagnostics);
    }

    [Fact]
    public async Task AllFailuresOrDisabledPartialResults_ThrowUnavailable()
    {
        var semantic = new Semantic { Handler = (_, _, _, _) => throw new RetrievalUnavailableException("unavailable") };
        var keyword = new Keyword { Handler = (_, _, _, _) => throw new RetrievalUnavailableException("unavailable") };
        await Assert.ThrowsAsync<RetrievalUnavailableException>(() => Service(semantic, keyword).SearchAsync(new HybridSearchRequest("query"), CancellationToken.None));
        await Assert.ThrowsAsync<RetrievalUnavailableException>(() => Service(semantic, new Keyword(), new HybridSearchOptions { EnablePartialResults = false })
            .SearchAsync(new HybridSearchRequest("query"), CancellationToken.None));
    }

    [Fact]
    public async Task BranchTimeout_CanProducePartialResults()
    {
        var semantic = new Semantic { Handler = async (_, _, _, token) => { await Task.Delay(Timeout.Infinite, token); return []; } };
        var result = await Service(semantic, new Keyword(), new HybridSearchOptions { BranchTimeoutSeconds = 1 })
            .SearchAsync(new HybridSearchRequest("query"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(result.IsPartial);
        Assert.Equal("semantic", Assert.Single(result.FailedRetrievers));
    }

    [Fact]
    public async Task CallerCancellation_IsNotConvertedToPartialResults()
    {
        using var cancellation = new CancellationTokenSource();
        var semantic = new Semantic { Handler = async (_, _, _, token) => { await Task.Delay(Timeout.Infinite, token); return []; } };
        var task = Service(semantic, new Keyword()).SearchAsync(new HybridSearchRequest("query"), cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task UnexpectedFailures_PropagateInsteadOfBeingSilentlyDegraded()
    {
        var failure = new InvalidOperationException("programming error");
        var semantic = new Semantic { Handler = (_, _, _, _) => throw failure };
        Assert.Same(failure, await Record.ExceptionAsync(() => Service(semantic, new Keyword()).SearchAsync(new HybridSearchRequest("query"), CancellationToken.None)));
    }

    [Theory]
    [InlineData("", 5)]
    [InlineData(" ", 5)]
    [InlineData("query", 0)]
    [InlineData("query", 21)]
    public async Task InvalidRequests_AreRejectedBeforeRetrieval(string query, int topK)
    {
        var semantic = new Semantic();
        var keyword = new Keyword();
        await Assert.ThrowsAsync<HybridSearchValidationException>(() => Service(semantic, keyword).SearchAsync(new HybridSearchRequest(query, topK), CancellationToken.None));
        Assert.Equal(0, semantic.Calls);
        Assert.Equal(0, keyword.Calls);
    }

    [Fact]
    public async Task CandidateBudget_IsCappedAndDiagnosticsRemainOptional()
    {
        var semantic = new Semantic();
        var result = await Service(semantic, new Keyword(), new HybridSearchOptions { CandidateMultiplier = 100, MaxCandidates = 100 })
            .SearchAsync(new HybridSearchRequest("query", 20), CancellationToken.None);
        Assert.Equal(100, semantic.CandidateK);
        Assert.Null(result.Diagnostics);
    }

    private static HybridSearchService Service(ISemanticRetriever semantic, IKeywordRetriever keyword, HybridSearchOptions? settings = null)
    {
        var options = Options.Create(settings ?? new HybridSearchOptions());
        return new HybridSearchService(semantic, keyword, new ReciprocalRankFusionService(options), options, NullLogger<HybridSearchService>.Instance);
    }

    private sealed class Semantic : ISemanticRetriever
    {
        public int Calls { get; private set; }
        public int CandidateK { get; private set; }
        public MetadataFilter? Filters { get; private set; }
        public Func<string, int, MetadataFilter?, CancellationToken, Task<IReadOnlyList<SearchCandidate>>>? Handler { get; set; }
        public Task<IReadOnlyList<SearchCandidate>> RetrieveAsync(string query, int candidateK, MetadataFilter? filters, CancellationToken token)
        {
            Calls++; CandidateK = candidateK; Filters = filters;
            return Handler?.Invoke(query, candidateK, filters, token) ?? Task.FromResult<IReadOnlyList<SearchCandidate>>([Candidate("s")]);
        }
    }

    private sealed class Keyword : IKeywordRetriever
    {
        public int Calls { get; private set; }
        public MetadataFilter? Filters { get; private set; }
        public Func<string, int, MetadataFilter?, CancellationToken, Task<IReadOnlyList<SearchCandidate>>>? Handler { get; set; }
        public Task<IReadOnlyList<KeywordSearchHit>> SearchAsync(KeywordRetrievalRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<IReadOnlyList<SearchCandidate>> RetrieveAsync(string query, int candidateK, MetadataFilter? filters, CancellationToken token)
        {
            Calls++; Filters = filters;
            return Handler?.Invoke(query, candidateK, filters, token) ?? Task.FromResult<IReadOnlyList<SearchCandidate>>([Candidate("k")]);
        }
    }
}
