using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class SemanticSearchStrategyTests
{
    [Fact]
    public async Task Search_ForwardsRequestAndReturnsIdsInSearchOrder()
    {
        var service = new FakeSearch();
        var strategy = new SemanticSearchStrategy(service, Options.Create(new RetrievalEvaluationOptions()));
        using var cancellation = new CancellationTokenSource();
        var ids = await strategy.SearchAsync("database timeout", 2, cancellation.Token);

        Assert.Equal("semantic", strategy.Name);
        Assert.Equal(new SemanticSearchRequest("database timeout", 20), service.Request);
        Assert.Equal(cancellation.Token, service.Token);
        Assert.Equal(new[] { "second", "first" }, ids);
    }

    [Fact]
    public async Task Search_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new SemanticSearchStrategy(new FakeSearch(), Options.Create(new RetrievalEvaluationOptions()))
                .SearchAsync("q", 2, cancellation.Token));
    }

    [Fact]
    public void Registration_ResolvesSemanticStrategy()
    {
        var services = new ServiceCollection().AddApplication();
        services.AddSingleton<ISemanticSearchService>(new FakeSearch());
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IRetrievalStrategy) &&
            descriptor.ImplementationType == typeof(SemanticSearchStrategy));
    }

    private sealed class FakeSearch : ISemanticSearchService
    {
        public SemanticSearchRequest? Request { get; private set; }
        public CancellationToken Token { get; private set; }

        public Task<SemanticSearchResponse> SearchAsync(SemanticSearchRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            Token = cancellationToken;
            return Task.FromResult(new SemanticSearchResponse(request.Query, 2, 2,
                [new("second", "Title 2", "Content 2", 0.9), new("first", "Title 1", "Content 1", 0.8)]));
        }

        public Task IndexAsync(IndexDocumentRequest request, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SearchCandidate>> RetrieveCandidatesAsync(
            string query, int candidateK, MetadataFilter? filters, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = new SemanticSearchRequest(query, candidateK, Filters: filters);
            Token = cancellationToken;
            return Task.FromResult<IReadOnlyList<SearchCandidate>>(
                [new("second-chunk", "second", "Content 2", 0.9), new("first-chunk", "first", "Content 1", 0.8)]);
        }
    }
}
