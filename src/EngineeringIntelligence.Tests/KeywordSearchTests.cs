using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class KeywordSearchTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task MissingQuery_IsRejectedBeforeRetrieval(string? query)
    {
        var retriever = new FakeRetriever();
        await Assert.ThrowsAsync<KeywordSearchValidationException>(() => Service(retriever).SearchAsync(new KeywordSearchRequest(query!), CancellationToken.None));
        Assert.Equal(0, retriever.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task InvalidTopK_IsRejected(int topK)
    {
        var retriever = new FakeRetriever();
        await Assert.ThrowsAsync<KeywordSearchValidationException>(() => Service(retriever).SearchAsync(new KeywordSearchRequest("payment", topK), CancellationToken.None));
        Assert.Equal(0, retriever.Calls);
    }

    [Fact]
    public async Task OversizedQueryAndInvalidFilters_AreRejected()
    {
        var retriever = new FakeRetriever();
        await Assert.ThrowsAsync<KeywordSearchValidationException>(() => Service(retriever).SearchAsync(new KeywordSearchRequest(new string('x', 2001)), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidMetadataException>(() => Service(retriever).SearchAsync(new KeywordSearchRequest("payment", Filters: new MetadataFilter(Service: " ")), CancellationToken.None));
        Assert.Equal(0, retriever.Calls);
    }

    [Fact]
    public async Task MapsRankIdentitySourceAndOriginalQueryWithoutCosineScores()
    {
        var retriever = new FakeRetriever
        {
            Hits = [new KeywordSearchHit("row-1", "title", "content", 0.25,
            new DocumentMetadata(Service: "payment-service", Source: "kb://runbook"))]
        };
        var response = await Service(retriever).SearchAsync(new KeywordSearchRequest(" payment ", Filters: new MetadataFilter(Service: "payment-service")), CancellationToken.None);
        Assert.Equal(" payment ", response.Query);
        Assert.Equal("keyword", response.SearchType);
        Assert.Equal("full_text", response.MatchType);
        var result = Assert.Single(response.Results);
        Assert.Equal("row-1", result.ChunkId);
        Assert.Equal(result.ChunkId, result.DocumentId);
        Assert.Equal(1, result.Rank);
        Assert.Equal(0.25, result.LexicalScore);
        Assert.Equal("kb://runbook", result.Source);
        Assert.Equal(5, retriever.Last!.TopK);
        Assert.True(response.DurationMs >= 0);
    }

    [Theory]
    [InlineData("e-pay-042", "E-PAY-042")]
    [InlineData(" HTTP 401 ", "HTTP 401")]
    [InlineData("NullReferenceException", null)]
    [InlineData("payment E-PAY-042", null)]
    public async Task ExactIdentifiers_AreSeparatedFromLinguisticMatching(string query, string? expected)
    {
        var retriever = new FakeRetriever();
        var response = await Service(retriever).SearchAsync(new KeywordSearchRequest(query), CancellationToken.None);
        Assert.Equal(expected, retriever.Last!.ExactErrorCode);
        Assert.Equal(expected is null ? "full_text" : "exact_identifier", response.MatchType);
    }

    [Fact]
    public void IngestionExtractsCanonicalCodesWithoutTreatingExceptionsAsErrorCodes()
    {
        var metadata = DocumentIdentifiers.Enrich(new DocumentMetadata(Service: "payment-service"),
            "e-pay-042 E-PAY-043 E-PAY-042 HTTP 401 HTTP\t403 NullReferenceException E-PAY-042suffix");
        Assert.Equal(new[] { "E-PAY-042", "E-PAY-043", "HTTP 401", "HTTP 403" }, metadata.ErrorCodes);
        Assert.Equal("payment-service", metadata.Service);
        Assert.Equal("{}", MetadataJson.SerializeFilters(new MetadataFilter(ErrorCodes: [])));
        Assert.Throws<InvalidMetadataException>(() => MetadataJson.Serialize(new DocumentMetadata(ErrorCodes: [null!])));
    }

    [Fact]
    public async Task Cancellation_PropagatesToRetriever()
    {
        using var cancellation = new CancellationTokenSource();
        var retriever = new FakeRetriever { Handler = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return []; } };
        var search = Service(retriever).SearchAsync(new KeywordSearchRequest("payment"), cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search);
        Assert.Equal(1, retriever.Calls);
    }

    [Fact]
    public async Task MetricsAndActivities_RecordCountsWithoutQueryOrMetadataValues()
    {
        var measurements = new List<string>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, listener) => { if (instrument.Meter.Name == AiTelemetry.Name && instrument.Name.StartsWith("ai.keyword.search.", StringComparison.Ordinal)) listener.EnableMeasurementEvents(instrument); };
        meter.SetMeasurementEventCallback<long>((instrument, _, tags, _) => { Assert.All(tags.ToArray(), tag => Assert.Contains(tag.Key, new[] { "status", "match_type" })); measurements.Add(instrument.Name); });
        meter.SetMeasurementEventCallback<double>((instrument, _, _, _) => measurements.Add(instrument.Name));
        meter.Start();
        var activities = new List<Activity>();
        using var traces = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AiTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => { if (activity.OperationName.StartsWith("ai.keyword.", StringComparison.Ordinal)) activities.Add(activity); }
        };
        ActivitySource.AddActivityListener(traces);
        var retriever = new FakeRetriever();
        await Service(retriever).SearchAsync(new KeywordSearchRequest("private", Filters: new MetadataFilter(Service: "sensitive")), CancellationToken.None);
        retriever.Handler = (_, _) => throw new InvalidOperationException("Do not log this query");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(retriever).SearchAsync(new KeywordSearchRequest("private"), CancellationToken.None));
        Assert.Equal(2, measurements.Count(x => x == "ai.keyword.search.requests"));
        Assert.Equal(2, measurements.Count(x => x == "ai.keyword.search.duration"));
        Assert.Single(measurements, x => x == "ai.keyword.search.failures");
        Assert.Single(measurements, x => x == "ai.keyword.search.zero_results");
        Assert.Contains(activities, activity => activity.OperationName == "ai.keyword.results.process");
        Assert.All(activities, activity => Assert.DoesNotContain(activity.TagObjects, tag => tag.Value?.ToString() is "private" or "sensitive"));
    }

    [Fact]
    public void Dataset_HasTwentyUniqueDocumentsWithValidMetadata()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EngineeringIntelligence.slnx"))) directory = directory.Parent;
        var json = File.ReadAllText(Path.Combine(directory!.FullName, "database", "seeds", "section-3.7-documents.json"));
        var documents = JsonSerializer.Deserialize<IndexDocumentRequest[]>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(documents.Length >= 20);
        Assert.Equal(documents.Length, documents.Select(document => document.Id).Distinct().Count());
        Assert.All(documents, document => { MetadataJson.Validate(document.Metadata); Assert.NotNull(document.Metadata!.Service); Assert.NotNull(document.Metadata.Team); });
    }

    private static KeywordSearchService Service(IKeywordSearchStore retriever) => new(retriever, Options.Create(new KeywordSearchOptions()), NullLogger<KeywordSearchService>.Instance);

    private sealed class FakeRetriever : IKeywordSearchStore
    {
        public int Calls { get; private set; }
        public KeywordRetrievalRequest? Last { get; private set; }
        public IReadOnlyList<KeywordSearchHit> Hits { get; init; } = [];
        public Func<KeywordRetrievalRequest, CancellationToken, Task<IReadOnlyList<KeywordSearchHit>>>? Handler { get; set; }
        public Task<IReadOnlyList<KeywordSearchHit>> SearchAsync(KeywordRetrievalRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            Last = request;
            return Handler?.Invoke(request, cancellationToken) ?? Task.FromResult(Hits);
        }
    }
}
