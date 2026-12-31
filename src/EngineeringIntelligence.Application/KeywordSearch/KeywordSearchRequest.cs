using System.Text.Json.Serialization;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record KeywordSearchRequest(string Query, int? TopK = null, MetadataFilter? Filters = null);

public sealed record KeywordSearchResult(string ChunkId, string DocumentId, string Title, string Content,
    double LexicalScore, int Rank, DocumentMetadata? Metadata, string? Source);

public sealed record KeywordSearchResponse(string Query, string SearchType, string MatchType, int ResultCount,
    double DurationMs, IReadOnlyList<KeywordSearchResult> Results);

public interface IKeywordSearchService
{
    Task<KeywordSearchResponse> SearchAsync(KeywordSearchRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<SearchCandidate>> RetrieveCandidatesAsync(string query, int candidateK, MetadataFilter? filters, CancellationToken cancellationToken);
}
