using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace EngineeringIntelligence.Infrastructure;

public sealed partial class PostgresEmbeddingVersionRepository(NpgsqlDataSource dataSource,
    IOptions<RetrievalEvaluationOptions>? evaluationOptions = null) : IEmbeddingVersionRepository
{
    private readonly RetrievalQualityGates _releaseGates = evaluationOptions?.Value.QualityGates ?? new RetrievalEvaluationOptions().QualityGates;
    public Task<EmbeddingVersion?> GetActiveAsync(CancellationToken cancellationToken = default)
        => FindAsync("status = 'Active'", null, cancellationToken);

    public Task<EmbeddingVersion?> GetByVersionAsync(string version, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return FindAsync("version = @version", version, cancellationToken);
    }

    private async Task<EmbeddingVersion?> FindAsync(string predicate, string? version, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT id,version,model_id,dimensions,normalize,chunk_size,chunk_overlap,
                   chunking_strategy,preprocessing_version,distance_metric,status,created_at,activated_at,
                   (to_jsonb(v)->>'indexing_started_at')::timestamptz,
                   coalesce((to_jsonb(v)->>'index_revision')::bigint,0)
            FROM embedding_versions v WHERE {predicate}
            """);
        if (version is not null) command.Parameters.AddWithValue("version", NpgsqlDbType.Varchar, version);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new EmbeddingVersion
        {
            Id = reader.GetGuid(0),
            Version = reader.GetString(1),
            ModelId = reader.GetString(2),
            Dimensions = reader.GetInt32(3),
            Normalize = reader.GetBoolean(4),
            ChunkSize = reader.GetInt32(5),
            ChunkOverlap = reader.GetInt32(6),
            ChunkingStrategy = reader.GetString(7),
            PreprocessingVersion = reader.GetString(8),
            DistanceMetric = reader.GetString(9),
            Status = Enum.Parse<EmbeddingVersionStatus>(reader.GetString(10)),
            CreatedAt = reader.GetFieldValue<DateTimeOffset>(11),
            ActivatedAt = reader.IsDBNull(12) ? null : reader.GetFieldValue<DateTimeOffset>(12),
            IndexingStartedAt = reader.IsDBNull(13) ? null : reader.GetFieldValue<DateTimeOffset>(13),
            IndexRevision = reader.GetInt64(14)
        };
    }
}
