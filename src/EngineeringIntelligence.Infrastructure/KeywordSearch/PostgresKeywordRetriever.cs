using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace EngineeringIntelligence.Infrastructure;

public sealed class PostgresKeywordRetriever(NpgsqlDataSource dataSource, ITenantContext tenantContext,
    IOptions<KeywordSearchOptions> options) : IKeywordSearchStore
{
    public async Task<IReadOnlyList<KeywordSearchHit>> SearchAsync(KeywordRetrievalRequest request, CancellationToken cancellationToken)
    {
        var maximum = request.IsCandidateRetrieval ? CandidateRetrievalLimits.Maximum : options.Value.MaxTopK;
        if (request.TopK < 1 || request.TopK > maximum) throw new ArgumentOutOfRangeException(nameof(request.TopK));
        cancellationToken.ThrowIfCancellationRequested();
        var tenantId = tenantContext.TenantId;
        var filters = MetadataJson.SerializeFilters(request.Filters);
        // Only these two fixed predicates vary. No user text is interpolated into SQL.
        var predicate = request.ExactErrorCode is null ? "search_vector @@ q.value" : "metadata @> @identifier";
        var sql = $"""
            WITH q AS (SELECT websearch_to_tsquery('english'::regconfig, @query) AS value)
            SELECT id, title, content, ts_rank_cd(search_vector, q.value)::double precision AS lexical_score, metadata
            FROM vector_documents CROSS JOIN q
            WHERE tenant_id = @tenantId AND (@filters = jsonb_build_object() OR metadata @> @filters) AND {predicate}
            ORDER BY lexical_score DESC, id COLLATE "C" ASC
            LIMIT @topK;
            """;
        using var activity = AiTelemetry.ActivitySource.StartActivity("ai.keyword.retrieve.postgresql");
        activity?.SetTag("db.system.name", "postgresql");
        activity?.SetTag("search.type", "keyword");
        activity?.SetTag("search.top_k", request.TopK);
        activity?.SetTag("search.filters.count", request.Filters?.CountActiveFilters() ?? 0);
        try
        {
            await using var command = dataSource.CreateCommand(sql);
            command.Parameters.AddWithValue("query", request.Query);
            command.Parameters.AddWithValue("tenantId", tenantId);
            command.Parameters.AddWithValue("topK", request.TopK);
            command.Parameters.Add("filters", NpgsqlDbType.Jsonb).Value = filters;
            if (request.ExactErrorCode is not null)
                command.Parameters.Add("identifier", NpgsqlDbType.Jsonb).Value = MetadataJson.Serialize(new DocumentMetadata(ErrorCodes: [request.ExactErrorCode]));
            var results = new List<KeywordSearchHit>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                    results.Add(new KeywordSearchHit(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetDouble(3),
                        MetadataJson.Deserialize(reader.IsDBNull(4) ? null : reader.GetString(4))));
            }
            activity?.SetTag("search.results.count", results.Count);
            activity?.SetStatus(ActivityStatusCode.Ok);
            return results;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            activity?.SetTag("error.type", exception.GetType().Name);
            throw;
        }
    }
}
