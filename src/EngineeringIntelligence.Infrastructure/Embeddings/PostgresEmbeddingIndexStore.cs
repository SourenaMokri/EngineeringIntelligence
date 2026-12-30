using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Npgsql;
using NpgsqlTypes;
using Pgvector;

namespace EngineeringIntelligence.Infrastructure;

public sealed partial class PostgresEmbeddingVersionRepository : IEmbeddingIndexStore
{
    private static NpgsqlCommand Cmd(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql,
        params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }

    private static async Task LockCorpus(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = Cmd(connection, transaction, "SELECT revision FROM embedding_corpus_revision WHERE id=1 FOR UPDATE");
        await command.ExecuteScalarAsync(token);
    }

    private static async Task<bool> Owns(NpgsqlConnection connection, NpgsqlTransaction transaction, ReindexLease job, CancellationToken token)
    {
        await using var command = Cmd(connection, transaction, """
            SELECT EXISTS(SELECT 1 FROM embedding_reindex_jobs WHERE id=@id AND lease_owner=@owner
                AND status='Running' AND NOT cancel_requested AND lease_until>now())
            """, ("id", job.Id), ("owner", job.Owner));
        return (bool)(await command.ExecuteScalarAsync(token))!;
    }

    public async Task<IReadOnlyList<EmbeddingVersion>> ListAsync(CancellationToken token)
    {
        var names = new List<string>();
        await using (var command = dataSource.CreateCommand("SELECT version FROM embedding_versions ORDER BY created_at,version"))
        await using (var reader = await command.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token)) names.Add(reader.GetString(0));
        var versions = new List<EmbeddingVersion>();
        foreach (var name in names) versions.Add((await GetByVersionAsync(name, token))!);
        return versions;
    }

    public async Task<EmbeddingVersion> CreateAsync(CreateEmbeddingVersionRequest request, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Version) || request.Version.Length > 50
            || request.ModelId != "amazon.titan-embed-text-v2:0" || request.Dimensions is not (256 or 512 or 1024)
            || request.ChunkSize is < 2 or > 50000 || request.ChunkOverlap < 0 || request.ChunkOverlap >= request.ChunkSize
            || request.ChunkingStrategy is not ("FixedCharacters" or "WholeDocument")
            || request.PreprocessingVersion != "TitleContentV1" || request.DistanceMetric != "Cosine")
            throw new ArgumentException("Invalid or unsupported embedding configuration.");
        await using var command = dataSource.CreateCommand("""
            INSERT INTO embedding_versions(id,version,model_id,dimensions,normalize,chunk_size,chunk_overlap,
                chunking_strategy,preprocessing_version,distance_metric,status)
            VALUES(@id,@version,@model,@dimensions,@normalize,@size,@overlap,@strategy,@preprocessing,@distance,'Draft')
            """);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("version", request.Version);
        command.Parameters.AddWithValue("model", request.ModelId);
        command.Parameters.AddWithValue("dimensions", request.Dimensions);
        command.Parameters.AddWithValue("normalize", request.Normalize);
        command.Parameters.AddWithValue("size", request.ChunkSize);
        command.Parameters.AddWithValue("overlap", request.ChunkOverlap);
        command.Parameters.AddWithValue("strategy", request.ChunkingStrategy);
        command.Parameters.AddWithValue("preprocessing", request.PreprocessingVersion);
        command.Parameters.AddWithValue("distance", request.DistanceMetric);
        try { await command.ExecuteNonQueryAsync(token); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        { throw new EmbeddingVersionConflictException("Embedding version already exists."); }
        return (await GetByVersionAsync(request.Version, token))!;
    }

    public async Task<ReindexProgress> QueueAsync(string version, string tenantId, ReindexRequest request, CancellationToken token)
    {
        var target = await GetByVersionAsync(version, token) ?? throw new KeyNotFoundException("Embedding version was not found.");
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await LockCorpus(connection, transaction, token);
        if (request.Cancel)
        {
            await using var cancel = Cmd(connection, transaction, """
                UPDATE embedding_reindex_jobs SET cancel_requested=true,
                  status='Cancelled',completed_at=now()
                WHERE embedding_version_id=@version AND tenant_id=@tenant AND status IN ('Queued','Running')
                """, ("version", target.Id), ("tenant", tenantId));
            await cancel.ExecuteNonQueryAsync(token);
        }
        else
        {
            await using var live = Cmd(connection, transaction, """
                SELECT id FROM embedding_reindex_jobs WHERE embedding_version_id=@version AND tenant_id=@tenant
                AND status IN ('Queued','Running')
                """, ("version", target.Id), ("tenant", tenantId));
            if (await live.ExecuteScalarAsync(token) is null)
            {
                Guid? resume = null;
                if (request.Resume)
                {
                    await using var previous = Cmd(connection, transaction, """
                        SELECT id FROM embedding_reindex_jobs WHERE embedding_version_id=@version AND tenant_id=@tenant
                        AND status IN ('Failed','Cancelled') ORDER BY created_at DESC LIMIT 1
                        """, ("version", target.Id), ("tenant", tenantId));
                    resume = await previous.ExecuteScalarAsync(token) as Guid?;
                }
                await using var enqueue = resume is { } id
                    ? Cmd(connection, transaction, """
                        UPDATE embedding_reindex_jobs SET status='Queued',cursor_id='',cancel_requested=false,
                        lease_owner=NULL,lease_until=NULL,completed_at=NULL,error=NULL,passes=0 WHERE id=@id
                        """, ("id", id))
                    : Cmd(connection, transaction, """
                        INSERT INTO embedding_reindex_jobs(id,embedding_version_id,tenant_id,status)
                        VALUES(@id,@version,@tenant,'Queued')
                        """, ("id", Guid.NewGuid()), ("version", target.Id), ("tenant", tenantId));
                await enqueue.ExecuteNonQueryAsync(token);
                await using var freeze = Cmd(connection, transaction, """
                    UPDATE embedding_versions SET indexing_started_at=coalesce(indexing_started_at,now()),
                    status=CASE WHEN status IN ('Active','Retired') THEN status ELSE 'Building' END WHERE id=@id
                    """, ("id", target.Id));
                await freeze.ExecuteNonQueryAsync(token);
            }
        }
        await transaction.CommitAsync(token);
        await connection.CloseAsync();
        return await ProgressAsync(version, tenantId, token) ?? throw new KeyNotFoundException("No re-index job exists.");
    }

    public async Task<ReindexProgress?> ProgressAsync(string version, string tenantId, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT j.id,j.embedding_version_id,j.status,j.processed,j.skipped,j.failed,j.cursor_id,j.passes,
                   j.created_at,j.started_at,j.completed_at,j.error
            FROM embedding_reindex_jobs j JOIN embedding_versions v ON v.id=j.embedding_version_id
            WHERE v.version=@version AND j.tenant_id=@tenant ORDER BY j.created_at DESC LIMIT 1
            """);
        command.Parameters.AddWithValue("version", version);
        command.Parameters.AddWithValue("tenant", tenantId);
        ReindexProgress progress;
        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            if (!await reader.ReadAsync(token)) return null;
            progress = new ReindexProgress(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2),
                reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetString(6), reader.GetInt32(7),
                reader.GetFieldValue<DateTimeOffset>(8), reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9),
                reader.IsDBNull(10) ? null : reader.GetFieldValue<DateTimeOffset>(10), reader.IsDBNull(11) ? null : reader.GetString(11));
        }
        await using var failures = dataSource.CreateCommand("SELECT document_id,chunk_id,source_revision,error FROM embedding_failed_chunks WHERE job_id=@id ORDER BY chunk_id LIMIT 100");
        failures.Parameters.AddWithValue("id", progress.Id);
        var failed = new List<FailedEmbeddingChunk>();
        await using (var reader = await failures.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token)) failed.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3)));
        return progress with { FailedChunks = failed };
    }

    public async Task<ReindexLease?> ClaimAsync(Guid owner, int leaseSeconds, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE embedding_reindex_jobs SET status='Running',lease_owner=@owner,lease_until=now()+make_interval(secs=>@lease),
              started_at=coalesce(started_at,now())
            WHERE id=(SELECT id FROM embedding_reindex_jobs WHERE NOT cancel_requested
              AND (status='Queued' OR status='Running' AND lease_until<now()) ORDER BY created_at
              FOR UPDATE SKIP LOCKED LIMIT 1)
            RETURNING id,embedding_version_id,tenant_id,cursor_id,passes
            """);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("lease", leaseSeconds);
        await using var reader = await command.ExecuteReaderAsync(token);
        return !await reader.ReadAsync(token) ? null : new ReindexLease(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), owner, reader.GetString(3), reader.GetInt32(4));
    }

    public async Task<bool> RenewAsync(ReindexLease job, int leaseSeconds, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE embedding_reindex_jobs SET lease_until=now()+make_interval(secs=>@lease)
            WHERE id=@id AND lease_owner=@owner AND status='Running' AND NOT cancel_requested AND lease_until>now()
            """);
        command.Parameters.AddWithValue("id", job.Id);
        command.Parameters.AddWithValue("owner", job.Owner);
        command.Parameters.AddWithValue("lease", leaseSeconds);
        return await command.ExecuteNonQueryAsync(token) == 1;
    }

    private const string DirtyDocument = """
        NOT EXISTS(SELECT 1 FROM embedding_document_manifests m WHERE m.embedding_version_id=@version
            AND m.document_id=d.id AND m.source_revision=d.source_revision
            AND m.chunk_count=(SELECT count(*) FROM versioned_embeddings e WHERE e.embedding_version_id=@version
                AND e.document_id=d.id AND e.source_revision=d.source_revision))
        """;

    public async Task<IReadOnlyList<IndexDocumentSource>> BatchAsync(ReindexLease job, int batchSize, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT d.id,d.title,d.content,d.tenant_id,d.source_revision FROM vector_documents d
            WHERE d.tenant_id=@tenant AND d.id COLLATE "C">@cursor COLLATE "C" AND ({DirtyDocument})
            ORDER BY d.id COLLATE "C" LIMIT @size
            """);
        command.Parameters.AddWithValue("tenant", job.TenantId);
        command.Parameters.AddWithValue("version", job.VersionId);
        command.Parameters.AddWithValue("cursor", job.CursorId);
        command.Parameters.AddWithValue("size", batchSize);
        var documents = new List<IndexDocumentSource>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) documents.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt64(4)));
        return documents;
    }

    public async Task<IReadOnlyDictionary<string, PreparedEmbedding>> ExistingAsync(Guid versionId, string documentId, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT chunk_id,content_snapshot,content_hash,embedding FROM versioned_embeddings
            WHERE embedding_version_id=@version AND document_id=@document
            """);
        command.Parameters.AddWithValue("version", versionId);
        command.Parameters.AddWithValue("document", documentId);
        var result = new Dictionary<string, PreparedEmbedding>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) result.Add(reader.GetString(0), new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetFieldValue<Vector>(3).ToArray()));
        return result;
    }

    public async Task<bool> CommitAsync(ReindexLease job, IndexDocumentSource document, IReadOnlyList<PreparedEmbedding> chunks, int skipped, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await LockCorpus(connection, transaction, token);
        if (!await Owns(connection, transaction, job, token)) return false;
        await using var current = Cmd(connection, transaction, """
            SELECT EXISTS(SELECT 1 FROM vector_documents WHERE id=@document AND tenant_id=@tenant AND source_revision=@revision)
            """, ("document", document.Id), ("tenant", job.TenantId), ("revision", document.Revision));
        if (!(bool)(await current.ExecuteScalarAsync(token))!) return false;
        foreach (var chunk in chunks)
        {
            await using var insert = Cmd(connection, transaction, """
                INSERT INTO versioned_embeddings(id,embedding_version_id,document_id,chunk_id,content_hash,embedding,source_revision,content_snapshot)
                VALUES(@id,@version,@document,@chunk,@hash,@embedding,@revision,@content)
                ON CONFLICT(embedding_version_id,chunk_id) DO UPDATE SET content_hash=EXCLUDED.content_hash,
                    embedding=EXCLUDED.embedding,source_revision=EXCLUDED.source_revision,content_snapshot=EXCLUDED.content_snapshot,updated_at=now()
                WHERE versioned_embeddings.document_id=EXCLUDED.document_id
                  AND (versioned_embeddings.content_hash IS DISTINCT FROM EXCLUDED.content_hash
                    OR versioned_embeddings.source_revision IS DISTINCT FROM EXCLUDED.source_revision)
                """, ("id", Guid.NewGuid()), ("version", job.VersionId), ("document", document.Id), ("chunk", chunk.ChunkId),
                ("hash", chunk.ContentHash), ("embedding", new Vector(chunk.Embedding)), ("revision", document.Revision), ("content", chunk.Content));
            await insert.ExecuteNonQueryAsync(token);
        }
        await using var reconcile = Cmd(connection, transaction, """
            DELETE FROM versioned_embeddings WHERE embedding_version_id=@version AND document_id=@document AND NOT(chunk_id=ANY(@chunks));
            INSERT INTO embedding_document_manifests(embedding_version_id,document_id,source_revision,chunk_count)
            VALUES(@version,@document,@revision,@count) ON CONFLICT(embedding_version_id,document_id)
            DO UPDATE SET source_revision=EXCLUDED.source_revision,chunk_count=EXCLUDED.chunk_count;
            DELETE FROM embedding_failed_chunks WHERE job_id=@job AND document_id=@document;
            UPDATE embedding_reindex_jobs SET processed=processed+@count,skipped=skipped+@skipped,
              failed=(SELECT count(*) FROM embedding_failed_chunks WHERE job_id=@job)
            WHERE id=@job AND lease_owner=@owner;
            """, ("version", job.VersionId), ("document", document.Id), ("revision", document.Revision), ("count", chunks.Count),
            ("chunks", chunks.Select(x => x.ChunkId).ToArray()), ("job", job.Id), ("owner", job.Owner), ("skipped", skipped));
        await reconcile.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
        return true;
    }

    public async Task FailDocumentAsync(ReindexLease job, IndexDocumentSource document, string chunkId, string error, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await LockCorpus(connection, transaction, token);
        if (!await Owns(connection, transaction, job, token)) return;
        await using var command = Cmd(connection, transaction, """
            INSERT INTO embedding_failed_chunks(job_id,document_id,chunk_id,source_revision,error)
            VALUES(@job,@document,@chunk,@revision,@error) ON CONFLICT(job_id,chunk_id)
            DO UPDATE SET source_revision=EXCLUDED.source_revision,error=EXCLUDED.error;
            UPDATE embedding_reindex_jobs SET failed=(SELECT count(*) FROM embedding_failed_chunks WHERE job_id=@job) WHERE id=@job
            """, ("job", job.Id), ("document", document.Id), ("chunk", chunkId), ("revision", document.Revision), ("error", error));
        await command.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
    }

    public async Task<bool> FinishPassAsync(ReindexLease job, int maxPasses, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await LockCorpus(connection, transaction, token);
        if (!await Owns(connection, transaction, job, token)) return true;
        await using var inspect = Cmd(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM vector_documents d WHERE d.tenant_id=@tenant AND ({DirtyDocument})),
              (SELECT count(*) FROM embedding_failed_chunks f JOIN vector_documents d ON d.id=f.document_id
                WHERE job_id=@job AND f.source_revision=d.source_revision),
              NOT EXISTS(SELECT 1 FROM vector_documents d WHERE ({DirtyDocument}))
                AND NOT EXISTS(SELECT 1 FROM embedding_reindex_jobs WHERE embedding_version_id=@version
                    AND id<>@job AND status IN ('Queued','Running'))
            """, ("version", job.VersionId), ("tenant", job.TenantId), ("job", job.Id));
        bool dirty; long failures; bool complete;
        await using (var reader = await inspect.ExecuteReaderAsync(token))
        { await reader.ReadAsync(token); dirty = reader.GetBoolean(0); failures = reader.GetInt64(1); complete = reader.GetBoolean(2); }
        var failed = failures > 0 || dirty && job.Passes + 1 >= maxPasses;
        var done = failed || !dirty;
        await using var update = Cmd(connection, transaction, """
            UPDATE embedding_reindex_jobs SET cursor_id='',passes=passes+1,status=@status,failed=@failures,
                completed_at=CASE WHEN @done THEN now() ELSE NULL END,
                error=CASE WHEN @failed THEN 'Re-index requires retry or reconciliation.' ELSE NULL END
            WHERE id=@job AND lease_owner=@owner;
            UPDATE embedding_versions SET status=CASE WHEN @failed THEN 'Failed' WHEN @done AND @complete THEN 'Ready' ELSE status END
            WHERE id=@version AND status NOT IN ('Active','Retired')
            """, ("job", job.Id), ("owner", job.Owner), ("version", job.VersionId), ("done", done), ("complete", complete), ("failed", failed), ("failures", failures), ("status", done ? (failed ? "Failed" : "Completed") : "Running"));
        await update.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
        return done;
    }

    public async Task EnsureIndexAsync(EmbeddingProfile profile, CancellationToken token)
    {
        if (profile.Dimensions is not (256 or 512 or 1024)) throw new ArgumentException("Unsupported index dimensions.");
        // Build without holding a job row or corpus lock, so long builds can renew their lease.
        var index = $"ix_embedding_{profile.VersionId:N}_{profile.Dimensions}";
        await using var command = dataSource.CreateCommand($"CREATE INDEX IF NOT EXISTS {index} ON versioned_embeddings USING hnsw ((embedding::vector({profile.Dimensions})) vector_cosine_ops) WHERE embedding_version_id='{profile.VersionId:D}'::uuid");
        command.CommandTimeout = 0;
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task EndAsync(ReindexLease job, string status, string? error, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("""
            WITH ended AS (UPDATE embedding_reindex_jobs SET status=@status,error=@error,completed_at=now()
            WHERE id=@id AND lease_owner=@owner AND status='Running' RETURNING embedding_version_id)
            UPDATE embedding_versions SET status='Failed' WHERE id IN (SELECT embedding_version_id FROM ended)
                AND status='Building' AND @status='Failed'
            """);
        command.Parameters.AddWithValue("id", job.Id); command.Parameters.AddWithValue("owner", job.Owner);
        command.Parameters.AddWithValue("version", job.VersionId); command.Parameters.AddWithValue("status", status);
        command.Parameters.Add("error", NpgsqlDbType.Text).Value = (object?)error ?? DBNull.Value;
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task<IndexStamp> StampAsync(Guid versionId, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("SELECT v.index_revision,c.revision FROM embedding_versions v CROSS JOIN embedding_corpus_revision c WHERE v.id=@id AND c.id=1");
        command.Parameters.AddWithValue("id", versionId);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new KeyNotFoundException("Embedding version was not found.");
        return new(reader.GetInt64(0), reader.GetInt64(1));
    }

    public async Task SaveEvaluationAsync(Guid versionId, string tenantId, IndexStamp stamp, IReadOnlyList<EvaluationReport> reports, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await LockCorpus(connection, transaction, token);
        await using var revision = Cmd(connection, transaction, "SELECT index_revision FROM embedding_versions WHERE id=@id FOR UPDATE", ("id", versionId));
        var actual = (long)(await revision.ExecuteScalarAsync(token))!;
        await using var corpus = Cmd(connection, transaction, "SELECT revision FROM embedding_corpus_revision WHERE id=1");
        if (actual != stamp.IndexRevision || (long)(await corpus.ExecuteScalarAsync(token))! != stamp.CorpusRevision)
            throw new EmbeddingVersionConflictException("The index or corpus changed during evaluation; repeat evaluation.");
        var evaluationRun = Guid.NewGuid();
        foreach (var report in reports)
        {
            await using var insert = Cmd(connection, transaction, """
                INSERT INTO embedding_version_evaluations(id,embedding_version_id,tenant_id,index_revision,corpus_revision,dataset_fingerprint,strategy,passed,gate_configuration,evaluation_run_id,report)
                VALUES(@id,@version,@tenant,@index,@corpus,@fingerprint,@strategy,@passed,@gates::jsonb,@run,@report::jsonb)
                """, ("id", Guid.NewGuid()), ("version", versionId), ("tenant", tenantId), ("index", stamp.IndexRevision),
                ("corpus", stamp.CorpusRevision), ("fingerprint", report.DatasetFingerprint), ("strategy", report.Strategy),
                ("passed", report.QualityGates?.Passed == true && RetrievalQualityGateEvaluator.Evaluate(report, _releaseGates).Passed),
                ("gates", JsonSerializer.Serialize(_releaseGates)), ("run", evaluationRun), ("report", JsonSerializer.Serialize(report)));
            await insert.ExecuteNonQueryAsync(token);
        }
        await transaction.CommitAsync(token);
    }

    public async Task SwitchAsync(string version, string tenantId, bool rollback, IReadOnlyList<string> strategies, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await LockCorpus(connection, transaction, token);
        await using var locks = Cmd(connection, transaction, "SELECT id FROM embedding_versions ORDER BY id FOR UPDATE");
        await locks.ExecuteNonQueryAsync(token);
        Guid target; string status; long indexRevision;
        await using (var lookup = Cmd(connection, transaction, "SELECT id,status,index_revision FROM embedding_versions WHERE version=@version", ("version", version)))
        await using (var reader = await lookup.ExecuteReaderAsync(token))
        {
            if (!await reader.ReadAsync(token)) throw new KeyNotFoundException("Embedding version was not found.");
            target = reader.GetGuid(0); status = reader.GetString(1); indexRevision = reader.GetInt64(2);
        }
        if (status != (rollback ? "Retired" : "Ready")) throw new EmbeddingVersionConflictException("Version is not eligible for this transition.");
        await using var validation = Cmd(connection, transaction, $"""
            SELECT EXISTS(SELECT 1 FROM vector_documents d WHERE ({DirtyDocument})),
              EXISTS(SELECT 1 FROM versioned_embeddings e LEFT JOIN vector_documents d ON d.id=e.document_id
                JOIN embedding_versions v ON v.id=e.embedding_version_id WHERE v.id=@version
                  AND (d.id IS NULL OR vector_dims(e.embedding)<>v.dimensions OR e.source_revision<>d.source_revision
                    OR vector_norm(e.embedding)=0 OR v.normalize AND abs(vector_norm(e.embedding)-1)>0.001)),
              EXISTS(SELECT 1 FROM embedding_reindex_jobs WHERE embedding_version_id=@version AND status IN ('Queued','Running')),
              EXISTS(SELECT 1 FROM embedding_failed_chunks f JOIN embedding_reindex_jobs j ON j.id=f.job_id
                JOIN vector_documents d ON d.id=f.document_id WHERE j.embedding_version_id=@version AND f.source_revision=d.source_revision
                  AND NOT EXISTS(SELECT 1 FROM embedding_document_manifests m WHERE m.embedding_version_id=@version
                    AND m.document_id=d.id AND m.source_revision=d.source_revision)),
              (SELECT revision FROM embedding_corpus_revision WHERE id=1)
            """, ("version", target));
        long corpusRevision;
        await using (var reader = await validation.ExecuteReaderAsync(token))
        {
            await reader.ReadAsync(token);
            if (Enumerable.Range(0, 4).Any(reader.GetBoolean)) throw new EmbeddingVersionConflictException("Index is incomplete, stale, invalid, failed, or still building.");
            corpusRevision = reader.GetInt64(4);
        }
        Guid? evaluationRun = null;
        foreach (var strategy in strategies)
        {
            await using var gate = Cmd(connection, transaction, """
                SELECT passed,evaluation_run_id FROM embedding_version_evaluations WHERE embedding_version_id=@version
                AND tenant_id=@tenant AND index_revision=@index AND corpus_revision=@corpus AND strategy=@strategy
                AND gate_configuration=@gates::jsonb
                ORDER BY created_at DESC LIMIT 1
                """, ("version", target), ("tenant", tenantId), ("index", indexRevision), ("corpus", corpusRevision), ("strategy", strategy), ("gates", JsonSerializer.Serialize(_releaseGates)));
            await using var gateReader = await gate.ExecuteReaderAsync(token);
            if (!await gateReader.ReadAsync(token) || !gateReader.GetBoolean(0))
                throw new EmbeddingVersionConflictException("Current index revision has not passed every required release gate.");
            var run = gateReader.GetGuid(1);
            if (evaluationRun is not null && evaluationRun != run)
                throw new EmbeddingVersionConflictException("Required strategies must pass together against the same dataset and evaluation run.");
            evaluationRun = run;
        }
        await using var switching = Cmd(connection, transaction, """
            INSERT INTO embedding_version_switches(id,previous_version_id,version_id,rollback)
              VALUES(@switch,(SELECT id FROM embedding_versions WHERE status='Active'),@version,@rollback);
            UPDATE embedding_versions SET status='Retired' WHERE status='Active';
            UPDATE embedding_versions SET status='Active',activated_at=now() WHERE id=@version
            """, ("switch", Guid.NewGuid()), ("version", target), ("rollback", rollback));
        await switching.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
    }

    public async Task<IndexDocumentSource> SaveSourceAsync(IndexDocumentRequest request, string tenantId, CancellationToken token)
    {
        var metadata = DocumentIdentifiers.Enrich(request.Metadata, request.Title + "\n" + request.Content);
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await LockCorpus(connection, transaction, token);
        await using var active = Cmd(connection, transaction, "SELECT id FROM embedding_versions WHERE status='Active'");
        if (await active.ExecuteScalarAsync(token) is not Guid activeId)
            throw new EmbeddingVersionConflictException("Register the legacy active version before ingesting documents.");
        await using var command = Cmd(connection, transaction, """
            INSERT INTO vector_documents(id,title,content,tenant_id,metadata)
            VALUES(@id,@title,@content,@tenant,@metadata::jsonb)
            ON CONFLICT(id) DO UPDATE SET title=EXCLUDED.title,content=EXCLUDED.content,metadata=EXCLUDED.metadata,updated_at=now()
            WHERE vector_documents.tenant_id=@tenant RETURNING id,title,content,tenant_id,source_revision
            """);
        command.Parameters.AddWithValue("id", request.Id); command.Parameters.AddWithValue("title", request.Title);
        command.Parameters.AddWithValue("content", request.Content); command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("metadata", MetadataJson.Serialize(metadata));
        IndexDocumentSource document;
        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            if (!await reader.ReadAsync(token)) throw new DocumentConflictException();
            document = new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt64(4));
        }
        await using var enqueue = Cmd(connection, transaction, """
            INSERT INTO embedding_reindex_jobs(id,embedding_version_id,tenant_id,status)
            VALUES(@id,@version,@tenant,'Queued')
            ON CONFLICT(embedding_version_id,tenant_id) WHERE status IN ('Queued','Running') DO NOTHING
            """, ("id", Guid.NewGuid()), ("version", activeId), ("tenant", tenantId));
        await enqueue.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
        return document;
    }

    public async Task AdvanceCursorAsync(ReindexLease job, string cursor, CancellationToken token)
    {
        await using var command = dataSource.CreateCommand("UPDATE embedding_reindex_jobs SET cursor_id=@cursor WHERE id=@id AND lease_owner=@owner AND status='Running'");
        command.Parameters.AddWithValue("id", job.Id); command.Parameters.AddWithValue("owner", job.Owner); command.Parameters.AddWithValue("cursor", cursor);
        await command.ExecuteNonQueryAsync(token);
    }
}
