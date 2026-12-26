using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace EngineeringIntelligence.Tests;

public sealed class SemanticSearchServiceTests
{
    [Fact]
    public async Task IndexAndSearch_EmbedCorrectTextAndPreserveDocumentMetadata()
    {
        using var cancellation = new CancellationTokenSource();
        var texts = new List<string>();
        var provider = new FakeEmbeddingService((text, token) =>
        {
            Assert.Equal(cancellation.Token, token);
            texts.Add(text);
            return Task.FromResult(new EmbeddingResult("fake", [1, 0], 1, 1));
        });
        var store = new InMemoryVectorStore();
        var service = CreateService(provider, store);
        await service.IndexAsync(new IndexDocumentRequest("id", "Title", "Content"), cancellation.Token);
        var response = await service.SearchAsync(new SemanticSearchRequest("query"), cancellation.Token);

        Assert.Equal(new[] { "Title\nContent", "query" }, texts);
        Assert.Equal("query", response.Query);
        Assert.Equal(1, response.TotalDocuments);
        Assert.Equal(1, response.ResultCount);
        var result = Assert.Single(response.Results);
        Assert.Equal(new SemanticSearchResult("id", "Title", "Content", 1), result);
    }

    [Fact]
    public async Task Search_AppliesTopKAndThresholdAndReportsUnfilteredDocumentCount()
    {
        var store = new InMemoryVectorStore();
        await store.UpsertAsync(new VectorDocument("best", "", "", [1, 0]), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("other", "", "", [0, 1]), CancellationToken.None);
        var provider = new FakeEmbeddingService((_, _) => Task.FromResult(new EmbeddingResult("fake", [1, 0], 1, 1)));

        var response = await CreateService(provider, store).SearchAsync(new SemanticSearchRequest("query", 1, 0.5), CancellationToken.None);

        Assert.Equal(2, response.TotalDocuments);
        Assert.Equal(1, response.ResultCount);
        Assert.Equal("best", Assert.Single(response.Results).Id);
    }

    [Fact]
    public async Task ProviderFailure_PropagatesWithoutIndexingOrWorkflowRetries()
    {
        var store = new InMemoryVectorStore();
        var failure = new AiProviderException(AiProviderFailure.Unavailable, new InvalidOperationException());
        var calls = 0;
        var provider = new FakeEmbeddingService((_, _) =>
        {
            calls++;
            return Task.FromException<EmbeddingResult>(failure);
        });
        var service = CreateService(provider, store);

        Assert.Same(failure, await Assert.ThrowsAsync<AiProviderException>(() => service.IndexAsync(new IndexDocumentRequest("id", "title", "content"), CancellationToken.None)));
        Assert.Equal(0, await store.CountAsync(CancellationToken.None));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Cancellation_PropagatesThroughIndexAndSearch()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var provider = new FakeEmbeddingService((_, token) => Task.FromCanceled<EmbeddingResult>(token));
        var service = CreateService(provider, new InMemoryVectorStore());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.IndexAsync(new IndexDocumentRequest("id", "title", "content"), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SearchAsync(new SemanticSearchRequest("query"), cancellation.Token));
    }

    private static SemanticSearchService CreateService(IEmbeddingService provider, IVectorStore store) => new(provider, store, NullLogger<SemanticSearchService>.Instance);
    private sealed class FakeEmbeddingService(Func<string, CancellationToken, Task<EmbeddingResult>> embed) : IEmbeddingService
    {
        public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default) => embed(text, cancellationToken);
    }
}
