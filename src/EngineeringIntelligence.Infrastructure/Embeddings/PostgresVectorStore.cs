using System.Diagnostics;
using System.Globalization;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Pgvector;

namespace EngineeringIntelligence.Infrastructure;

public sealed class PostgresVectorStore(
    NpgsqlDataSource dataSource,
    ITenantContext tenantContext,
    IOptions<VectorSearchOptions> options,
    ILogger<PostgresVectorStore> logger) : IVectorStore
{
    public async Task UpsertAsync(VectorDocument document, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId;
        if (document.TenantId != tenantId) throw new DocumentConflictException();
        _ = VectorSimilarity.CosineSimilarity(document.Embedding, document.Embedding);
        var metadata = MetadataJson.Serialize(document.Metadata);
        const string sql = """
            INSERT INTO vector_documents
            (
                id,
                title,
                content,
                embedding,
                tenant_id,
                metadata
            )
            VALUES
            (
                @id,
                @title,
                @content,
                @embedding,
                @tenantId,
                @metadata
            )
            ON CONFLICT (id)
            DO UPDATE SET
                title = EXCLUDED.title,
                content = EXCLUDED.content,
                embedding = EXCLUDED.embedding,
                metadata = EXCLUDED.metadata,
                updated_at = NOW()
            WHERE vector_documents.tenant_id = @tenantId;
            """;

        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("id", document.Id);
        command.Parameters.AddWithValue("title", document.Title);
        command.Parameters.AddWithValue("content", document.Content);
        command.Parameters.AddWithValue("embedding", new Vector(document.Embedding));
        command.Parameters.AddWithValue("tenantId", tenantId);
        command.Parameters.Add("metadata", NpgsqlDbType.Jsonb).Value = metadata;
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0) throw new DocumentConflictException();
    }

    public Task<IReadOnlyList<SemanticSearchResult>> SearchAsync(
        float[] queryEmbedding,
        int topK,
        double? minimumScore,
        CancellationToken cancellationToken,
        MetadataFilter? filters = null) => SearchCoreAsync(queryEmbedding, topK, minimumScore, cancellationToken, filters, false);

    public Task<IReadOnlyList<SemanticSearchResult>> SearchCandidatesAsync(float[] queryEmbedding, int candidateK,
        CancellationToken cancellationToken, MetadataFilter? filters = null)
        => SearchCoreAsync(queryEmbedding, candidateK, null, cancellationToken, filters, true);

    private async Task<IReadOnlyList<SemanticSearchResult>> SearchCoreAsync(float[] queryEmbedding, int topK,
        double? minimumScore, CancellationToken cancellationToken, MetadataFilter? filters, bool candidateRetrieval)
    {
        const string sql = """
            SELECT
                id,
                title,
                content,
                1 - (embedding <=> @queryEmbedding) AS score,
                metadata
            FROM vector_documents
            WHERE
                tenant_id = @tenantId
                AND embedding IS NOT NULL
                AND (@filters = '{}'::jsonb OR metadata @> @filters)
                AND (@minimumScore IS NULL
                OR 1 - (embedding <=> @queryEmbedding) >= @minimumScore)
            ORDER BY embedding <=> @queryEmbedding ASC
            LIMIT @topK;
            """;

        var started = Stopwatch.GetTimestamp();
        using var activity = AiTelemetry.ActivitySource.StartActivity("ai.vector.search");
        activity?.SetTag("db.system.name", "postgresql");
        activity?.SetTag("db.operation.name", "SELECT");
        activity?.SetTag("vector.top_k", topK);
        var filterCount = filters?.CountActiveFilters() ?? 0;
        activity?.SetTag("vector.filters.applied", filterCount > 0);
        activity?.SetTag("vector.filters.count", filterCount);
        var status = "success";
        try
        {
            var efSearch = candidateRetrieval ? options.Value.GetCandidateEfSearch(topK) : options.Value.GetEffectiveEfSearch(topK);
            var filterJson = MetadataJson.SerializeFilters(filters);
            var tenantId = tenantContext.TenantId;
            activity?.SetTag("vector.ef_search", efSearch);
            cancellationToken.ThrowIfCancellationRequested();
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var configure = new NpgsqlCommand("SELECT set_config('hnsw.ef_search', @efSearch, true), set_config('hnsw.iterative_scan', @iterativeScan, true);", connection, transaction))
            {
                configure.Parameters.AddWithValue("efSearch", efSearch.ToString(CultureInfo.InvariantCulture));
                configure.Parameters.AddWithValue("iterativeScan", options.Value.HnswIterativeScan);
                await configure.ExecuteScalarAsync(cancellationToken);
            }

            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue("queryEmbedding", new Vector(queryEmbedding));
            command.Parameters.AddWithValue("topK", topK);
            command.Parameters.AddWithValue("tenantId", tenantId);
            command.Parameters.Add("filters", NpgsqlDbType.Jsonb).Value = filterJson;
            command.Parameters.Add("minimumScore", NpgsqlDbType.Double).Value = (object?)minimumScore ?? DBNull.Value;
            var results = new List<SemanticSearchResult>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    results.Add(new SemanticSearchResult(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetDouble(3),
                        MetadataJson.Deserialize(reader.IsDBNull(4) ? null : reader.GetString(4))));
                }
            }
            // The reader must be closed before committing on this connection.
            await transaction.CommitAsync(cancellationToken);
            VectorSearchTelemetry.Results.Record(results.Count);
            activity?.SetTag("vector.results.count", results.Count);
            if (results.Count > 0)
            {
                VectorSearchTelemetry.TopScore.Record(results[0].Score);
                activity?.SetTag("vector.top_score", results[0].Score);
            }
            activity?.SetStatus(ActivityStatusCode.Ok);
            logger.LogInformation("Vector database search completed. TopK: {TopK}, EfSearch: {EfSearch}, FilterCount: {FilterCount}, ResultCount: {ResultCount}, DurationMs: {DurationMs}",
                topK, efSearch, filterCount, results.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return results;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = "cancelled";
            throw;
        }
        catch (Exception exception)
        {
            status = "error";
            VectorSearchTelemetry.Errors.Add(1);
            activity?.SetStatus(ActivityStatusCode.Error);
            activity?.SetTag("error.type", exception.GetType().Name);
            logger.LogWarning("Vector database search failed. ErrorType: {ErrorType}", exception.GetType().Name);
            throw;
        }
        finally
        {
            activity?.SetTag("vector.status", status);
            var tags = new TagList { { "status", status }, { "filters_applied", filterCount > 0 } };
            VectorSearchTelemetry.Requests.Add(1, tags);
            VectorSearchTelemetry.Duration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
        }
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT COUNT(*)
            FROM vector_documents WHERE tenant_id = @tenantId;
            """;

        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("tenantId", tenantContext.TenantId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(result);
    }
}
