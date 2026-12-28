using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Infrastructure;

namespace EngineeringIntelligence.Tests;

public sealed class InMemoryVectorStoreTests
{
    [Fact]
    public async Task FiltersAndTenants_UseAndSemanticsAllTagsAndPreventOverwrites()
    {
        var tenant = new TestTenantContext();
        var store = new InMemoryVectorStore(tenant);
        await store.UpsertAsync(new VectorDocument("owned", "title", "content", [1, 0], "tenant-a",
            new DocumentMetadata(Department: "Engineering", Environment: "prod", Tags: ["sql", "aws"])), CancellationToken.None);
        Assert.Single(await store.SearchAsync([1, 0], 3, 0.5, CancellationToken.None,
            new MetadataFilter(Department: "Engineering", Environment: "prod", Tags: ["aws", "sql"])));
        Assert.Empty(await store.SearchAsync([1, 0], 3, null, CancellationToken.None, new MetadataFilter(Tags: ["aws", "missing"])));
        Assert.Empty(await store.SearchAsync([1, 0], 3, null, CancellationToken.None, new MetadataFilter(Department: "Sales")));
        tenant.TenantId = "tenant-b";
        Assert.Equal(0, await store.CountAsync(CancellationToken.None));
        Assert.Empty(await store.SearchAsync([1, 0], 3, null, CancellationToken.None));
        await Assert.ThrowsAsync<DocumentConflictException>(() => store.UpsertAsync(new VectorDocument("owned", "replacement", "", [1, 0], "tenant-b"), CancellationToken.None));
        await store.UpsertAsync(new VectorDocument("other", "", "", [1, 0], "tenant-b"), CancellationToken.None);
        tenant.TenantId = "tenant-a";
        Assert.Equal(1, await store.CountAsync(CancellationToken.None));
        Assert.Equal("title", Assert.Single(await store.SearchAsync([1, 0], 3, null, CancellationToken.None)).Title);
    }

    [Fact]
    public async Task Upsert_ReplacesExistingDocumentWithoutIncreasingCount()
    {
        var store = new InMemoryVectorStore(new TestTenantContext());
        await store.UpsertAsync(new VectorDocument("id", "old", "old", [0, 1], "tenant-a"), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("id", "new", "content", [1, 0], "tenant-a"), CancellationToken.None);

        Assert.Equal(1, await store.CountAsync(CancellationToken.None));
        var result = Assert.Single(await store.SearchAsync([1, 0], 3, null, CancellationToken.None));
        Assert.Equal("new", result.Title);
        Assert.Equal("content", result.Content);
        Assert.Equal(1d, result.Score);
    }

    [Fact]
    public async Task Search_RanksByScoreThenOrdinalIdAndLimitsResults()
    {
        var store = new InMemoryVectorStore(new TestTenantContext());
        foreach (var id in new[] { "b", "a", "A" })
            await store.UpsertAsync(new VectorDocument(id, id, id, [1, 0], "tenant-a"), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("other", "other", "other", [0, 1], "tenant-a"), CancellationToken.None);

        var results = await store.SearchAsync([1, 0], 2, null, CancellationToken.None);

        Assert.Equal(new[] { "A", "a" }, results.Select(x => x.Id));
        Assert.All(results, result => Assert.Equal(1d, result.Score));
    }

    [Fact]
    public async Task Search_IncludesThresholdBoundaryAndFiltersLowerScores()
    {
        var store = new InMemoryVectorStore(new TestTenantContext());
        await store.UpsertAsync(new VectorDocument("same", "", "", [1, 0], "tenant-a"), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("orthogonal", "", "", [0, 1], "tenant-a"), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("opposite", "", "", [-1, 0], "tenant-a"), CancellationToken.None);

        Assert.Equal(new[] { "same", "orthogonal" },
            (await store.SearchAsync([1, 0], 3, 0, CancellationToken.None)).Select(x => x.Id));
    }

    [Fact]
    public async Task EmptyStore_ReturnsZeroCountAndNoResults()
    {
        var store = new InMemoryVectorStore(new TestTenantContext());
        Assert.Equal(0, await store.CountAsync(CancellationToken.None));
        Assert.Empty(await store.SearchAsync([1, 0], 3, null, CancellationToken.None));
    }

    [Fact]
    public async Task Cancellation_IsHonoredEvenForEmptyStore()
    {
        var store = new InMemoryVectorStore(new TestTenantContext());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.UpsertAsync(new VectorDocument("id", "", "", [1], "tenant-a"), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SearchAsync([1], 3, null, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.CountAsync(cancellation.Token));
    }
}
