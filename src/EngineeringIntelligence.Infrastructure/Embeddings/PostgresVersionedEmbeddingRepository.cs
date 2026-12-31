using System.Globalization;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Pgvector;

namespace EngineeringIntelligence.Infrastructure;

public sealed class PostgresVersionedEmbeddingRepository(NpgsqlDataSource dataSource, ITenantContext tenantContext,
    IOptions<VectorSearchOptions>? searchOptions = null)
    : IVersionedEmbeddingRepository
{
    public async Task<IReadOnlyList<SearchCandidate>> SearchAsync(EmbeddingProfile profile, float[] queryEmbedding, int topK,
        MetadataFilter? filters, double? minimumScore, CancellationToken token)
    {
        if (profile.Dimensions is not (256 or 512 or 1024) || queryEmbedding.Length != profile.Dimensions)
            throw new ArgumentException("Embedding dimensions do not match the selected profile.");
        _ = VectorSimilarity.CosineSimilarity(queryEmbedding, queryEmbedding);
        MetadataJson.ValidateFilters(filters);
        if (topK < 1 || topK > 1000) throw new ArgumentOutOfRangeException(nameof(topK));
        var settings = searchOptions?.Value ?? new VectorSearchOptions();
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using (var configure = new NpgsqlCommand("SELECT set_config('hnsw.ef_search',@ef,true),set_config('hnsw.iterative_scan',@mode,true)", connection, transaction))
        {
            configure.Parameters.AddWithValue("ef", Math.Max(settings.HnswEfSearch, topK).ToString(CultureInfo.InvariantCulture));
            configure.Parameters.AddWithValue("mode", settings.HnswIterativeScan);
            await configure.ExecuteScalarAsync(token);
        }
        await using var command = new NpgsqlCommand($"""
            SELECT e.chunk_id,e.document_id,e.content_snapshot,
              1-(e.embedding::vector({profile.Dimensions}) <=> @query) AS score,d.title,d.metadata
            FROM versioned_embeddings e JOIN vector_documents d ON d.id=e.document_id
            WHERE e.embedding_version_id='{profile.VersionId:D}'::uuid AND d.tenant_id=@tenant AND (@filters = jsonb_build_object() OR d.metadata @> @filters)
              AND (@minimum IS NULL OR 1-(e.embedding::vector({profile.Dimensions}) <=> @query)>=@minimum)
            ORDER BY e.embedding::vector({profile.Dimensions}) <=> @query,e.chunk_id COLLATE "C" LIMIT @topK
            """, connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantContext.TenantId);
        command.Parameters.AddWithValue("query", new Vector(queryEmbedding));
        command.Parameters.AddWithValue("topK", topK);
        command.Parameters.Add("filters", NpgsqlDbType.Jsonb).Value = MetadataJson.SerializeFilters(filters);
        command.Parameters.Add("minimum", NpgsqlDbType.Double).Value = (object?)minimumScore ?? DBNull.Value;
        var results = new List<SearchCandidate>();
        await using (var reader = await command.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token)) results.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetDouble(3))
            { Title = reader.GetString(4), Metadata = MetadataJson.Deserialize(reader.IsDBNull(5) ? null : reader.GetString(5)) });
        await transaction.CommitAsync(token);
        return results;
    }

    public async Task<IReadOnlyList<KeywordSearchHit>> KeywordAsync(EmbeddingProfile profile, KeywordRetrievalRequest request, CancellationToken token)
    {
        var predicate = request.ExactErrorCode is null ? "to_tsvector('english'::regconfig,e.content_snapshot) @@ q.value" : "d.metadata @> @identifier";
        await using var command = dataSource.CreateCommand($"""
            WITH q AS(SELECT websearch_to_tsquery('english'::regconfig,@query) value)
            SELECT e.chunk_id,d.title,e.content_snapshot,
              ts_rank_cd(to_tsvector('english'::regconfig,e.content_snapshot),q.value)::double precision,d.metadata,e.document_id
            FROM versioned_embeddings e JOIN vector_documents d ON d.id=e.document_id CROSS JOIN q
            WHERE e.embedding_version_id=@version AND d.tenant_id=@tenant AND (@filters = jsonb_build_object() OR d.metadata @> @filters) AND {predicate}
            ORDER BY 4 DESC,e.chunk_id COLLATE "C" LIMIT @topK
            """);
        command.Parameters.AddWithValue("version", profile.VersionId);
        command.Parameters.AddWithValue("tenant", tenantContext.TenantId);
        command.Parameters.AddWithValue("query", request.Query);
        command.Parameters.AddWithValue("topK", request.TopK);
        command.Parameters.Add("filters", NpgsqlDbType.Jsonb).Value = MetadataJson.SerializeFilters(request.Filters);
        if (request.ExactErrorCode is not null) command.Parameters.Add("identifier", NpgsqlDbType.Jsonb).Value =
            MetadataJson.Serialize(new DocumentMetadata(ErrorCodes: [request.ExactErrorCode]));
        var results = new List<KeywordSearchHit>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) results.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetDouble(3),
            MetadataJson.Deserialize(reader.IsDBNull(4) ? null : reader.GetString(4)))
        { DocumentId = reader.GetString(5) });
        return results;
    }

    public async Task<IReadOnlyList<SearchCandidate>> SearchAsync(Guid versionId, float[] queryEmbedding, int topK,
        CancellationToken cancellationToken = default)
    {
        CandidateRetrievalLimits.Validate(topK);
        _ = VectorSimilarity.CosineSimilarity(queryEmbedding, queryEmbedding);
        await using var command = dataSource.CreateCommand("""
            SELECT e.chunk_id,e.document_id,d.content,1-(e.embedding <=> @query) AS score
            FROM versioned_embeddings e JOIN vector_documents d ON d.id=e.document_id
            WHERE e.embedding_version_id=@version AND d.tenant_id=@tenant
            ORDER BY e.embedding <=> @query,e.chunk_id COLLATE "C" LIMIT @topK
            """);
        command.Parameters.AddWithValue("version", NpgsqlDbType.Uuid, versionId);
        command.Parameters.AddWithValue("tenant", NpgsqlDbType.Text, tenantContext.TenantId);
        command.Parameters.AddWithValue("query", new Vector(queryEmbedding));
        command.Parameters.AddWithValue("topK", topK);
        var results = new List<SearchCandidate>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            results.Add(new SearchCandidate(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetDouble(3)));
        return results;
    }

    public async Task<VersionedEmbedding?> GetAsync(Guid versionId, string chunkId, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT e.id,e.embedding_version_id,e.document_id,e.chunk_id,e.content_hash,e.embedding,e.created_at,e.updated_at
            FROM versioned_embeddings e JOIN vector_documents d ON d.id=e.document_id
            WHERE e.embedding_version_id=@version AND e.chunk_id=@chunk AND d.tenant_id=@tenant
            """);
        command.Parameters.AddWithValue("version", NpgsqlDbType.Uuid, versionId);
        command.Parameters.AddWithValue("chunk", NpgsqlDbType.Text, chunkId);
        command.Parameters.AddWithValue("tenant", NpgsqlDbType.Text, tenantContext.TenantId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new VersionedEmbedding(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), reader.GetFieldValue<Vector>(5).ToArray(), reader.GetFieldValue<DateTimeOffset>(6),
            reader.GetFieldValue<DateTimeOffset>(7));
    }

    public async Task UpsertAsync(VersionedEmbedding embedding, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO versioned_embeddings
                (id,embedding_version_id,document_id,chunk_id,content_hash,embedding,created_at,updated_at)
            SELECT @id,@version,@document,@chunk,@hash,@embedding,@created,@updated
            FROM vector_documents d WHERE d.id=@document AND d.tenant_id=@tenant
            ON CONFLICT (embedding_version_id,chunk_id) DO UPDATE
            SET content_hash=EXCLUDED.content_hash,embedding=EXCLUDED.embedding,updated_at=EXCLUDED.updated_at
            WHERE versioned_embeddings.document_id=EXCLUDED.document_id
            """);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, embedding.Id);
        command.Parameters.AddWithValue("version", NpgsqlDbType.Uuid, embedding.EmbeddingVersionId);
        command.Parameters.AddWithValue("document", NpgsqlDbType.Text, embedding.DocumentId);
        command.Parameters.AddWithValue("chunk", NpgsqlDbType.Text, embedding.ChunkId);
        command.Parameters.AddWithValue("hash", NpgsqlDbType.Varchar, embedding.ContentHash);
        command.Parameters.AddWithValue("embedding", new Vector(embedding.Embedding));
        command.Parameters.AddWithValue("created", NpgsqlDbType.TimestampTz, embedding.CreatedAt);
        command.Parameters.AddWithValue("updated", NpgsqlDbType.TimestampTz, embedding.UpdatedAt);
        command.Parameters.AddWithValue("tenant", NpgsqlDbType.Text, tenantContext.TenantId);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0) throw new DocumentConflictException();
    }
}
