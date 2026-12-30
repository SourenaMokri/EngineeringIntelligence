using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Npgsql;

namespace EngineeringIntelligence.Tests;

public sealed class RetrievalAdapterTests
{
    [Theory]
    [InlineData(AiProviderFailure.Validation)]
    [InlineData(AiProviderFailure.AccessDenied)]
    public async Task SemanticValidationAndAuthorization_AreNotDegraded(AiProviderFailure kind)
    {
        var failure = new AiProviderException(kind, new Exception("private"));
        var adapter = new SemanticRetriever(new SemanticService(failure));
        Assert.Same(failure, await Assert.ThrowsAsync<AiProviderException>(() => adapter.RetrieveAsync("query", 20, null, CancellationToken.None)));
    }

    [Theory]
    [InlineData("42501")]
    [InlineData("42703")]
    public async Task DatabasePermissionsAndProgrammingErrors_AreNotDegraded(string sqlState)
    {
        var failure = new PostgresException("private", "ERROR", "ERROR", sqlState);
        var adapter = new KeywordRetriever(new KeywordService(failure));
        Assert.Same(failure, await Assert.ThrowsAsync<PostgresException>(() => adapter.RetrieveAsync("query", 20, null, CancellationToken.None)));
    }

    [Fact]
    public async Task TransientTransportFailure_IsNormalizedForPartialResults()
    {
        var failure = new NpgsqlException("transport unavailable", new IOException("connection lost"));
        var adapter = new KeywordRetriever(new KeywordService(failure));
        var error = await Assert.ThrowsAsync<RetrievalUnavailableException>(() => adapter.RetrieveAsync("query", 20, null, CancellationToken.None));
        Assert.Same(failure, error.InnerException);
    }

    private sealed class SemanticService(Exception error) : ISemanticSearchService
    {
        public Task IndexAsync(IndexDocumentRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<SemanticSearchResponse> SearchAsync(SemanticSearchRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<IReadOnlyList<SearchCandidate>> RetrieveCandidatesAsync(string query, int count, MetadataFilter? filters, CancellationToken token) => throw error;
    }

    private sealed class KeywordService(Exception error) : IKeywordSearchService
    {
        public Task<KeywordSearchResponse> SearchAsync(KeywordSearchRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<IReadOnlyList<SearchCandidate>> RetrieveCandidatesAsync(string query, int count, MetadataFilter? filters, CancellationToken token) => throw error;
    }
}
