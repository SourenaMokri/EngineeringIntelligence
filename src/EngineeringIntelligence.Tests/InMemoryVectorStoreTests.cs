using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Infrastructure;

namespace EngineeringIntelligence.Tests;

public sealed class InMemoryVectorStoreTests
{
    [Fact]
    public async Task Upsert_ReplacesExistingDocumentWithoutIncreasingCount()
    {
        var store = new InMemoryVectorStore();
        await store.UpsertAsync(new VectorDocument("id", "old", "old", [0, 1]), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("id", "new", "content", [1, 0]), CancellationToken.None);

        Assert.Equal(1, await store.CountAsync(CancellationToken.None));
        var result = Assert.Single(await store.SearchAsync([1, 0], 3, null, CancellationToken.None));
        Assert.Equal("new", result.Title);
        Assert.Equal("content", result.Content);
        Assert.Equal(1d, result.Score);
    }

    [Fact]
    public async Task Search_RanksByScoreThenOrdinalIdAndLimitsResults()
    {
        var store = new InMemoryVectorStore();
        foreach (var id in new[] { "b", "a", "A" })
            await store.UpsertAsync(new VectorDocument(id, id, id, [1, 0]), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("other", "other", "other", [0, 1]), CancellationToken.None);

        var results = await store.SearchAsync([1, 0], 2, null, CancellationToken.None);

        Assert.Equal(new[] { "A", "a" }, results.Select(x => x.Id));
        Assert.All(results, result => Assert.Equal(1d, result.Score));
    }

    [Fact]
    public async Task Search_IncludesThresholdBoundaryAndFiltersLowerScores()
    {
        var store = new InMemoryVectorStore();
        await store.UpsertAsync(new VectorDocument("same", "", "", [1, 0]), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("orthogonal", "", "", [0, 1]), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("opposite", "", "", [-1, 0]), CancellationToken.None);

        Assert.Equal(new[] { "same", "orthogonal" },
            (await store.SearchAsync([1, 0], 3, 0, CancellationToken.None)).Select(x => x.Id));
    }

    [Fact]
    public async Task EmptyStore_ReturnsZeroCountAndNoResults()
    {
        var store = new InMemoryVectorStore();
        Assert.Equal(0, await store.CountAsync(CancellationToken.None));
        Assert.Empty(await store.SearchAsync([1, 0], 3, null, CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_IsHonoredEvenForEmptyStore()
    {
        var store = new InMemoryVectorStore();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.UpsertAsync(new VectorDocument("id", "", "", [1]), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SearchAsync([1], 3, null, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.CountAsync(cancellation.Token));
    }
}
