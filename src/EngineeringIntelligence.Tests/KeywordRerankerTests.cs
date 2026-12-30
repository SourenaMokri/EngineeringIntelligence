using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Tests;

public sealed class KeywordRerankerTests
{
    private readonly KeywordReranker _reranker = new();

    [Fact]
    public async Task MatchingTerms_ChangeOrderAndPreserveOriginalValues()
    {
        var results = await _reranker.RerankAsync("Database timeout",
        [
            new("semantic-first", "database recovery", 0.9, 1),
            new("keyword-first", "DATABASE timeout", 0.2, 2),
            new("unrelated", "network recovery", 0.8, 3)
        ]);

        Assert.Equal(new[] { "keyword-first", "semantic-first", "unrelated" }, results.Select(result => result.ChunkId));
        Assert.Equal(new[] { 1d, 0.5d, 0d }, results.Select(result => result.RelevanceScore));
        Assert.Equal(new[] { 1, 2, 3 }, results.Select(result => result.NewRank));
        Assert.Equal(0.2, results[0].RetrievalScore);
        Assert.Equal(2, results[0].OriginalRank);
        Assert.Equal("DATABASE timeout", results[0].Content);
    }

    [Fact]
    public async Task Tokenization_IsCaseInsensitiveUnicodeAwareAndDeduplicatesQueryTerms()
    {
        var results = await _reranker.RerankAsync("CAFÉ café HTTP_401, 42",
            [new("match", "café HTTP_401 42", 0.1, 1), new("partial", "http 401 42", 0.9, 2)]);

        Assert.Equal(1d, results[0].RelevanceScore);
        Assert.Equal(1d / 3, results[1].RelevanceScore, 12);
    }

    [Theory]
    [InlineData("payment")]
    [InlineData(" ")]
    [InlineData("!?")]
    public async Task EqualScores_UseOriginalRankInsteadOfRetrievalScore(string query)
    {
        var results = await _reranker.RerankAsync(query,
            [new("later", "payment", 1, 2), new("earlier", "payment", 0.1, 1)]);

        Assert.Equal(new[] { "earlier", "later" }, results.Select(result => result.ChunkId));
        Assert.Equal(query == "payment" ? 1d : 0d, results[0].RelevanceScore);
    }

    [Fact]
    public async Task EmptyCandidates_ReturnEmptyResults()
        => Assert.Empty(await _reranker.RerankAsync("query", []));

    [Fact]
    public async Task Cancellation_IsHonouredEvenWithNoCandidates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _reranker.RerankAsync("query", [], cancellation.Token));
    }
}
