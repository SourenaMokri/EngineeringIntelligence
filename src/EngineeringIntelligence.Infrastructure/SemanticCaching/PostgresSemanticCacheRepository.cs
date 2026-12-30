using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Npgsql;
using Pgvector;

namespace EngineeringIntelligence.Infrastructure;

public sealed class PostgresSemanticCacheRepository(NpgsqlDataSource source) : ISemanticCacheRepository
{
    private const string Columns = "id,owner_hash,scope_hash,generation,question,question_hash,response,embedding_version,dimensions,generation_model_id,prompt_version,cache_version,input_tokens,output_tokens,estimated_generation_cost,created_at,expires_at,last_accessed_at,hit_count";
    public async Task<long> GetGenerationAsync(string ownerHash, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("INSERT INTO semantic_cache_generations(owner_hash,generation) VALUES ($1,0) ON CONFLICT(owner_hash) DO UPDATE SET owner_hash=EXCLUDED.owner_hash RETURNING generation");
        cmd.Parameters.AddWithValue(ownerHash);
        return (long)(await cmd.ExecuteScalarAsync(token))!;
    }
    public async Task<IReadOnlyList<SemanticCacheCandidate>> SearchAsync(CacheScope scope, EmbeddingProfile profile, float[] vector, int count, CancellationToken token)
    {
        if (vector.Length != profile.Dimensions || profile.Dimensions is not (256 or 512 or 1024)) throw new ArgumentException("Incompatible cache embedding.");
        // MATERIALIZED is a dimension safety boundary: incompatible rows never reach <=>.
        await using var cmd = source.CreateCommand($"""
            WITH compatible AS MATERIALIZED (
                SELECT * FROM semantic_cache_entries WHERE owner_hash=$1 AND scope_hash=$2 AND generation=$3
                AND embedding_version=$4 AND dimensions=$5 AND expires_at > now() AND embedding IS NOT NULL
                AND generation=(SELECT generation FROM semantic_cache_generations WHERE owner_hash=$1))
            SELECT {Columns}, 1 - (embedding <=> $6) AS similarity FROM compatible
            ORDER BY embedding <=> $6, id LIMIT $7
            """);
        cmd.Parameters.AddWithValue(scope.OwnerHash); cmd.Parameters.AddWithValue(scope.ScopeHash);
        cmd.Parameters.AddWithValue(scope.Generation); cmd.Parameters.AddWithValue(profile.VersionId.ToString());
        cmd.Parameters.AddWithValue(profile.Dimensions); cmd.Parameters.AddWithValue(new Vector(vector)); cmd.Parameters.AddWithValue(count);
        await using var reader = await cmd.ExecuteReaderAsync(token);
        var results = new List<SemanticCacheCandidate>();
        while (await reader.ReadAsync(token)) results.Add(new(Read(reader), reader.GetDouble(19)));
        return results;
    }
    public async Task<CachedAnswer?> UpsertAsync(CacheScope scope, CachedAnswer answer, float[]? vector, CancellationToken token)
    {
        await using var connection = await source.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using var fence = new NpgsqlCommand("SELECT generation FROM semantic_cache_generations WHERE owner_hash=$1 FOR UPDATE", connection, transaction);
        fence.Parameters.AddWithValue(scope.OwnerHash);
        var generation = await fence.ExecuteScalarAsync(token);
        if (generation is not long current || current != scope.Generation) return null;
        await using var cmd = new NpgsqlCommand($"""
            INSERT INTO semantic_cache_entries ({Columns},embedding)
            VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,NULL,0,$18)
            ON CONFLICT(scope_hash,question_hash) DO UPDATE SET
                response=EXCLUDED.response,embedding=EXCLUDED.embedding,dimensions=EXCLUDED.dimensions,
                input_tokens=EXCLUDED.input_tokens,output_tokens=EXCLUDED.output_tokens,
                estimated_generation_cost=EXCLUDED.estimated_generation_cost,created_at=EXCLUDED.created_at,
                expires_at=EXCLUDED.expires_at,last_accessed_at=NULL,hit_count=0
            RETURNING {Columns}
            """, connection, transaction);
        cmd.Parameters.AddWithValue(answer.Id); cmd.Parameters.AddWithValue(scope.OwnerHash); cmd.Parameters.AddWithValue(scope.ScopeHash);
        cmd.Parameters.AddWithValue(scope.Generation); cmd.Parameters.AddWithValue(answer.Question); cmd.Parameters.AddWithValue(answer.QuestionHash);
        cmd.Parameters.AddWithValue(answer.Response); cmd.Parameters.AddWithValue(answer.EmbeddingVersion); cmd.Parameters.AddWithValue(answer.Dimensions);
        cmd.Parameters.AddWithValue(answer.GenerationModelId); cmd.Parameters.AddWithValue(answer.PromptVersion); cmd.Parameters.AddWithValue(answer.CacheVersion);
        cmd.Parameters.AddWithValue(answer.InputTokens); cmd.Parameters.AddWithValue(answer.OutputTokens); cmd.Parameters.AddWithValue(answer.EstimatedGenerationCost);
        cmd.Parameters.AddWithValue(answer.CreatedAt); cmd.Parameters.AddWithValue(answer.ExpiresAt);
        cmd.Parameters.Add(new NpgsqlParameter { DataTypeName = "vector", Value = vector is null ? DBNull.Value : new Vector(vector) });
        CachedAnswer stored;
        await using (var reader = await cmd.ExecuteReaderAsync(token)) { await reader.ReadAsync(token); stored = Read(reader); }
        await transaction.CommitAsync(token);
        return stored;
    }
    public async Task TouchAsync(CacheScope scope, Guid id, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("UPDATE semantic_cache_entries SET hit_count=hit_count+1,last_accessed_at=now() WHERE id=$1 AND scope_hash=$2 AND generation=$3 AND expires_at>now()");
        cmd.Parameters.AddWithValue(id); cmd.Parameters.AddWithValue(scope.ScopeHash); cmd.Parameters.AddWithValue(scope.Generation);
        await cmd.ExecuteNonQueryAsync(token);
    }
    public async Task<bool> DeleteAsync(string ownerHash, Guid? id, CancellationToken token)
    {
        await GetGenerationAsync(ownerHash, token);
        await using var connection = await source.OpenConnectionAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await using var fence = new NpgsqlCommand("SELECT generation FROM semantic_cache_generations WHERE owner_hash=$1 FOR UPDATE", connection, tx);
        fence.Parameters.AddWithValue(ownerHash); await fence.ExecuteScalarAsync(token);
        await using var delete = new NpgsqlCommand("DELETE FROM semantic_cache_entries WHERE owner_hash=$1" + (id.HasValue ? " AND id=$2" : ""), connection, tx);
        delete.Parameters.AddWithValue(ownerHash); if (id.HasValue) delete.Parameters.AddWithValue(id.Value);
        var count = await delete.ExecuteNonQueryAsync(token);
        if (count > 0 || !id.HasValue)
        {
            await using var bump = new NpgsqlCommand("UPDATE semantic_cache_generations SET generation=generation+1 WHERE owner_hash=$1", connection, tx);
            bump.Parameters.AddWithValue(ownerHash); await bump.ExecuteNonQueryAsync(token);
        }
        await tx.CommitAsync(token);
        return count > 0 || !id.HasValue;
    }
    public async Task<CacheEntryPage> ListAsync(string ownerHash, int page, int size, CancellationToken token)
    {
        if (page < 1 || size is < 1 or > 100) throw new ArgumentException("Invalid pagination.");
        await using var cmd = source.CreateCommand($"SELECT {Columns},count(*) OVER() FROM semantic_cache_entries WHERE owner_hash=$1 AND expires_at>now() AND generation=(SELECT generation FROM semantic_cache_generations WHERE owner_hash=$1) ORDER BY created_at DESC,id LIMIT $2 OFFSET $3");
        cmd.Parameters.AddWithValue(ownerHash); cmd.Parameters.AddWithValue(size); cmd.Parameters.AddWithValue(((long)page - 1) * size);
        var entries = new List<CachedAnswer>(); long total = 0;
        await using (var reader = await cmd.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token)) { entries.Add(Read(reader)); total = reader.GetInt64(19); }
        if (entries.Count == 0) total = (await StatsAsync(ownerHash, token)).Entries;
        return new(page, size, total, entries);
    }
    public async Task<SemanticCacheStats> StatsAsync(string ownerHash, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("SELECT count(*),coalesce(sum(hit_count),0)::bigint,coalesce(sum(estimated_generation_cost),0) FROM semantic_cache_entries WHERE owner_hash=$1 AND expires_at>now() AND generation=(SELECT generation FROM semantic_cache_generations WHERE owner_hash=$1)");
        cmd.Parameters.AddWithValue(ownerHash);
        await using var reader = await cmd.ExecuteReaderAsync(token); await reader.ReadAsync(token);
        return new(reader.GetInt64(0), reader.GetInt64(1), reader.GetDecimal(2));
    }
    public async Task<int> CleanupAsync(int batchSize, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            DELETE FROM semantic_cache_entries WHERE id IN (
                SELECT e.id FROM semantic_cache_entries e JOIN semantic_cache_generations g USING(owner_hash)
                WHERE e.expires_at<=now() OR e.generation<>g.generation
                ORDER BY e.expires_at LIMIT $1 FOR UPDATE OF e SKIP LOCKED)
            """);
        cmd.Parameters.AddWithValue(batchSize);
        return await cmd.ExecuteNonQueryAsync(token);
    }
    private static CachedAnswer Read(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt64(3),
        r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetInt32(8), r.GetString(9), r.GetString(10),
        r.GetString(11), r.GetInt32(12), r.GetInt32(13), r.GetDecimal(14), r.GetFieldValue<DateTimeOffset>(15),
        r.GetFieldValue<DateTimeOffset>(16), r.IsDBNull(17) ? null : r.GetFieldValue<DateTimeOffset>(17), r.GetInt64(18));
}
