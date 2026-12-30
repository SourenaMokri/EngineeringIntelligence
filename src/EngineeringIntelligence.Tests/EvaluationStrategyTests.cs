using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class EvaluationStrategyTests
{
    [Fact]
    public async Task AllAdapters_GroupParentDocumentsBeforeCutoffAndForwardFilters()
    {
        var source = new FakeSearch();
        var options = Options.Create(new RetrievalEvaluationOptions());
        var reranking = new RerankingService(new ReverseReranker(), new ReverseReranker(), NullLogger<RerankingService>.Instance);
        IRetrievalStrategy[] strategies = [new SemanticSearchStrategy(source, options),
            new KeywordSearchStrategy(source, options), new HybridSearchStrategy(source, options),
            new RerankedSearchStrategy(source, reranking, options)];
        var filters = new MetadataFilter(Tags: ["section-3.7"], Service: "api");
        using var cancellation = new CancellationTokenSource();
        foreach (var strategy in strategies)
        {
            var ids = await strategy.SearchAsync("query", 2, filters, cancellation.Token);
            Assert.Equal(strategy.Name == "reranked" ? new[] { "parent-b", "parent-a" }
                : new[] { "parent-a", "parent-b" }, ids);
            Assert.Same(filters, source.Filters);
            Assert.Equal(20, source.Depth);
            Assert.Equal(cancellation.Token, source.Token);
        }
    }

    [Fact]
    public async Task PartialHybridRetrieval_IsNotScoredAsAQualityFailure()
    {
        var source = new FakeSearch { Partial = true };
        await Assert.ThrowsAsync<RetrievalUnavailableException>(() =>
            new HybridSearchStrategy(source, Options.Create(new RetrievalEvaluationOptions())).SearchAsync("q", 2, default));
    }

    [Fact]
    public async Task RerankingFallback_IsNotMisreportedAsBedrockQuality()
    {
        var reranking = new RerankingService(new ReverseReranker(), new FailingReranker(), NullLogger<RerankingService>.Instance);
        await Assert.ThrowsAsync<RetrievalUnavailableException>(() =>
            new RerankedSearchStrategy(new FakeSearch(), reranking, Options.Create(new RetrievalEvaluationOptions()))
                .SearchAsync("q", 2, default));
    }

    private sealed class FakeSearch : ISemanticSearchService, IKeywordSearchService, IHybridSearchService
    {
        public bool Partial { get; init; }
        public MetadataFilter? Filters { get; private set; }
        public int Depth { get; private set; }
        public CancellationToken Token { get; private set; }
        private static SearchCandidate[] Candidates =>
        [new("c1", "parent-a", "a1", 0.9), new("c2", "parent-a", "a2", 0.8), new("c3", "parent-b", "b", 0.7)];

        public Task<IReadOnlyList<SearchCandidate>> RetrieveCandidatesAsync(string query, int candidateK,
            MetadataFilter? filters, CancellationToken cancellationToken)
        {
            Filters = filters;
            Depth = candidateK;
            Token = cancellationToken;
            return Task.FromResult<IReadOnlyList<SearchCandidate>>(Candidates);
        }
        public Task<HybridSearchResponse> SearchAsync(HybridSearchRequest request, CancellationToken cancellationToken)
        {
            Filters = request.Filters;
            Depth = request.TopK;
            Token = cancellationToken;
            return Task.FromResult(new HybridSearchResponse(Candidates.Select(candidate => new HybridSearchResult(
                candidate.ChunkId, candidate.DocumentId, candidate.Content, candidate.Score, null)).ToArray(), Partial, [], null));
        }
        public Task<SemanticSearchResponse> SearchAsync(SemanticSearchRequest request, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<KeywordSearchResponse> SearchAsync(KeywordSearchRequest request, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task IndexAsync(IndexDocumentRequest request, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class ReverseReranker : IReranker
    {
        public Task<IReadOnlyList<RerankedResult>> RerankAsync(string query, IReadOnlyList<RerankCandidate> candidates,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<RerankedResult>>(
                candidates.Reverse().Select((candidate, index) => new RerankedResult(candidate.ChunkId,
                    candidate.Content, candidate.RetrievalScore, 1, candidate.OriginalRank, index + 1)).ToArray());
    }
    private sealed class FailingReranker : IReranker
    {
        public Task<IReadOnlyList<RerankedResult>> RerankAsync(string query, IReadOnlyList<RerankCandidate> candidates,
            CancellationToken cancellationToken = default) => throw new InvalidDataException("invalid output");
    }
}
