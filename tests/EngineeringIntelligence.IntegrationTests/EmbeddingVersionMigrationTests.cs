using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Infrastructure;
using Npgsql;
using NpgsqlTypes;
using Pgvector;

namespace EngineeringIntelligence.IntegrationTests;

public sealed partial class PostgresVectorSearchTests
{
    [PostgresFact]
    public async Task TextIdentifierMigration_PreservesExistingEmbeddingAndSupportsLosslessRollback()
    {
        await ApplyEmbeddingMigration("006-embedding-versions.up.sql");
        await ApplyEmbeddingMigration("007-versioned-embeddings.up.sql");
        var version = await InsertEmbeddingVersion("v1", dimensions: 2);
        var id = Guid.NewGuid();
        var document = Guid.NewGuid();
        var chunk = Guid.NewGuid();
        await using (var insert = _source.CreateCommand("""
            INSERT INTO versioned_embeddings (id,embedding_version_id,document_id,chunk_id,content_hash,embedding,created_at,updated_at)
            VALUES (@id,@version,@document,@chunk,repeat('a',64),'[1,0]', '2026-01-01Z', '2026-01-02Z');
            CREATE TEMP TABLE embedding_before AS SELECT * FROM versioned_embeddings;
            """))
        {
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("version", version);
            insert.Parameters.AddWithValue("document", document);
            insert.Parameters.AddWithValue("chunk", chunk);
            await insert.ExecuteNonQueryAsync();
        }
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.up.sql");
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.up.sql");
        await using (var check = _source.CreateCommand("""
            SELECT e.id,e.embedding_version_id,e.document_id,e.chunk_id,
                   e.content_hash=b.content_hash AND e.embedding=b.embedding
                   AND e.created_at=b.created_at AND e.updated_at=b.updated_at
            FROM versioned_embeddings e JOIN embedding_before b ON b.id=e.id
            """))
        await using (var reader = await check.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(id, reader.GetGuid(0));
            Assert.Equal(version, reader.GetGuid(1));
            Assert.Equal(document.ToString(), reader.GetString(2));
            Assert.Equal(chunk.ToString(), reader.GetString(3));
            Assert.True(reader.GetBoolean(4));
        }
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.down.sql");
        await using var restored = _source.CreateCommand("""
            SELECT NOT EXISTS (SELECT * FROM versioned_embeddings EXCEPT SELECT * FROM embedding_before)
                AND (SELECT count(*) FROM versioned_embeddings)=1
            """);
        Assert.Equal(true, await restored.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task VersionedRepository_RoundTripsTextIdsAndPreservesLegacyVectorsAndTenantIsolation()
    {
        await ApplyEmbeddingMigration("006-embedding-versions.up.sql");
        await ApplyEmbeddingMigration("007-versioned-embeddings.up.sql");
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.up.sql");
        var version = await InsertEmbeddingVersion("v1", "Active");
        await Store().UpsertAsync(new VectorDocument("doc-001", "Title", "Content", Vector(1, 0), "tenant-a"), CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        var repository = new PostgresVersionedEmbeddingRepository(_source, _tenant);
        var row = new VersionedEmbedding(Guid.NewGuid(), version, "doc-001", "doc-001/chunk-01",
            new string('a', 64), Vector(1, 0), now, now);
        await repository.UpsertAsync(row);
        var saved = await repository.GetAsync(version, row.ChunkId);
        Assert.NotNull(saved);
        Assert.Equal(row.Id, saved.Id);
        Assert.Equal(row.EmbeddingVersionId, saved.EmbeddingVersionId);
        Assert.Equal(row.DocumentId, saved.DocumentId);
        Assert.Equal(row.ChunkId, saved.ChunkId);
        Assert.Equal(row.Embedding, saved.Embedding);
        var secondVersion = await InsertEmbeddingVersion("v2", dimensions: 2);
        await repository.UpsertAsync(row with { Id = Guid.NewGuid(), EmbeddingVersionId = secondVersion, Embedding = [1, 0] });
        var result = Assert.Single(await repository.SearchAsync(version, Vector(1, 0), 1));
        Assert.Equal(row.DocumentId, result.DocumentId);
        Assert.Equal(row.ChunkId, result.ChunkId);
        await repository.UpsertAsync(row with { Id = Guid.NewGuid(), ContentHash = new string('b', 64) });
        Assert.Equal(row.Id, (await repository.GetAsync(version, row.ChunkId))!.Id);
        Assert.Equal("doc-001", Assert.Single(await Store().SearchAsync(Vector(1, 0), 1, null, CancellationToken.None)).Id);
        await using (var check = _source.CreateCommand("SELECT embedding=@vector FROM vector_documents WHERE id='doc-001'"))
        {
            check.Parameters.AddWithValue("vector", new Vector(row.Embedding));
            Assert.Equal(true, await check.ExecuteScalarAsync());
        }
        var versions = new PostgresEmbeddingVersionRepository(_source);
        Assert.Equal(version, (await versions.GetActiveAsync())!.Id);
        Assert.Equal(version, (await versions.GetByVersionAsync("v1"))!.Id);
        Assert.Null(await versions.GetByVersionAsync("missing"));
        var otherTenant = new PostgresVersionedEmbeddingRepository(_source, new TestTenantContext("tenant-b"));
        Assert.Null(await otherTenant.GetAsync(version, row.ChunkId));
        Assert.Empty(await otherTenant.SearchAsync(version, Vector(1, 0), 1));
        await Assert.ThrowsAsync<DocumentConflictException>(() => otherTenant.UpsertAsync(row));
    }

    private string ReadEmbeddingMigration(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EngineeringIntelligence.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory.FullName, "database", "migrations", name))
            .Replace("public.", $"\"{_schema}\".", StringComparison.Ordinal);
    }

    private async Task ApplyEmbeddingMigration(string name)
    {
        // The admin pool resets/rolls back a failed explicit migration transaction on return.
        await using var command = _admin.CreateCommand(ReadEmbeddingMigration(name));
        await command.ExecuteNonQueryAsync();
    }

    private async Task<Guid> InsertEmbeddingVersion(string version, string status = "Draft",
        int dimensions = 1024, int chunkSize = 500, int overlap = 50)
    {
        var id = Guid.NewGuid();
        await using var command = _source.CreateCommand("""
            INSERT INTO embedding_versions
                (id,version,model_id,dimensions,normalize,chunk_size,chunk_overlap,
                 chunking_strategy,preprocessing_version,distance_metric,status)
            VALUES (@id,@version,'test-model',@dimensions,true,@size,@overlap,'Fixed','v1','Cosine',@status)
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("version", version);
        command.Parameters.AddWithValue("dimensions", dimensions);
        command.Parameters.AddWithValue("size", chunkSize);
        command.Parameters.AddWithValue("overlap", overlap);
        command.Parameters.AddWithValue("status", status);
        await command.ExecuteNonQueryAsync();
        return id;
    }

    [PostgresFact]
    public async Task EmbeddingVersions_ValidateLifecycleConstraintsAndSingleActiveVersion()
    {
        await ApplyEmbeddingMigration("006-embedding-versions.up.sql");
        await ApplyEmbeddingMigration("006-embedding-versions.up.sql");
        foreach (var status in new[] { "Draft", "Building", "Ready", "Active", "Retired", "Failed" })
            await InsertEmbeddingVersion("v-" + status, status);

        var active = await Assert.ThrowsAsync<PostgresException>(() => InsertEmbeddingVersion("another-active", "Active"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, active.SqlState);
        Assert.Equal("ux_embedding_versions_active", active.ConstraintName);
        var duplicateVersion = await Assert.ThrowsAsync<PostgresException>(() => InsertEmbeddingVersion("v-Draft"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicateVersion.SqlState);

        foreach (var invalid in new[]
        {
            (Dimensions: 0, Size: 500, Overlap: 50, Status: "Draft"),
            (Dimensions: 1024, Size: 0, Overlap: 0, Status: "Draft"),
            (Dimensions: 1024, Size: 500, Overlap: -1, Status: "Draft"),
            (Dimensions: 1024, Size: 500, Overlap: 500, Status: "Draft"),
            (Dimensions: 1024, Size: 500, Overlap: 50, Status: "Unknown")
        })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => InsertEmbeddingVersion("invalid",
                invalid.Status, invalid.Dimensions, invalid.Size, invalid.Overlap));
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        }

        await using (var timestamps = _source.CreateCommand("SELECT created_at,activated_at FROM embedding_versions LIMIT 1"))
        await using (var reader = await timestamps.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(DateTimeKind.Utc, reader.GetDateTime(0).Kind);
            Assert.True(reader.IsDBNull(1));
        }

        var rollback = await Assert.ThrowsAsync<PostgresException>(() => ApplyEmbeddingMigration("006-embedding-versions.down.sql"));
        Assert.Equal("P0001", rollback.SqlState);
        await using var count = _source.CreateCommand("SELECT count(*) FROM embedding_versions");
        Assert.Equal(6L, await count.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task VersionedEmbeddings_EnforceForeignKeysAndUniqueVersionChunkPairs()
    {
        await ApplyEmbeddingMigration("006-embedding-versions.up.sql");
        await ApplyEmbeddingMigration("007-versioned-embeddings.up.sql");
        await ApplyEmbeddingMigration("007-versioned-embeddings.up.sql");
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.up.sql");
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.up.sql");
        var first = await InsertEmbeddingVersion("v1", dimensions: 2);
        var second = await InsertEmbeddingVersion("v2", dimensions: 3);
        var chunk = "doc-001/chunk-01";
        var document = "doc-001";

        async Task Insert(Guid version, float[] vector)
        {
            await using var command = _source.CreateCommand("""
                INSERT INTO versioned_embeddings
                    (id,embedding_version_id,document_id,chunk_id,content_hash,embedding)
                VALUES (@id,@version,@document,@chunk,@hash,@embedding)
                """);
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("version", version);
            command.Parameters.AddWithValue("document", NpgsqlDbType.Text, document);
            command.Parameters.AddWithValue("chunk", NpgsqlDbType.Text, chunk);
            command.Parameters.AddWithValue("hash", new string('a', 64));
            command.Parameters.AddWithValue("embedding", new Vector(vector));
            await command.ExecuteNonQueryAsync();
        }

        await Insert(first, [1, 0]);
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => Insert(first, [1, 0]));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        await Insert(second, [1, 0, 0]); // Same chunk in another version is allowed.
        var missingVersion = await Assert.ThrowsAsync<PostgresException>(() => Insert(Guid.NewGuid(), [1, 0]));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, missingVersion.SqlState);

        var identifierRollback = await Assert.ThrowsAsync<PostgresException>(() =>
            ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.down.sql"));
        Assert.Equal("P0001", identifierRollback.SqlState);
        await using (var identifiers = _source.CreateCommand("SELECT document_id,chunk_id FROM versioned_embeddings"))
        await using (var reader = await identifiers.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                Assert.Equal(document, reader.GetString(0));
                Assert.Equal(chunk, reader.GetString(1));
            }
        }

        await using (var indexes = _admin.CreateCommand("""
            SELECT indexname FROM pg_indexes WHERE schemaname=@schema AND tablename='versioned_embeddings'
            """))
        {
            indexes.Parameters.AddWithValue("schema", _schema);
            await using var reader = await indexes.ExecuteReaderAsync();
            var names = new List<string>();
            while (await reader.ReadAsync()) names.Add(reader.GetString(0));
            Assert.Contains("ix_versioned_embeddings_version", names);
            Assert.Contains("ix_versioned_embeddings_document", names);
        }

        var rollback = await Assert.ThrowsAsync<PostgresException>(() => ApplyEmbeddingMigration("007-versioned-embeddings.down.sql"));
        Assert.Equal("P0001", rollback.SqlState);
        await using var count = _source.CreateCommand("SELECT count(*) FROM versioned_embeddings");
        Assert.Equal(2L, await count.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task EmbeddingMigrations_RollBackEmptyTablesInReverseOrderAndCanBeRepeated()
    {
        await ApplyEmbeddingMigration("006-embedding-versions.up.sql");
        await ApplyEmbeddingMigration("007-versioned-embeddings.up.sql");
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.up.sql");
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.down.sql");
        await ApplyEmbeddingMigration("008-versioned-embedding-text-identifiers.down.sql");
        await ApplyEmbeddingMigration("007-versioned-embeddings.down.sql");
        await ApplyEmbeddingMigration("007-versioned-embeddings.down.sql");
        await ApplyEmbeddingMigration("006-embedding-versions.down.sql");
        await ApplyEmbeddingMigration("006-embedding-versions.down.sql");
        await using var check = _source.CreateCommand("SELECT to_regclass(@versions),to_regclass(@embeddings)");
        check.Parameters.AddWithValue("versions", $"\"{_schema}\".embedding_versions");
        check.Parameters.AddWithValue("embeddings", $"\"{_schema}\".versioned_embeddings");
        await using var reader = await check.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.True(reader.IsDBNull(0));
        Assert.True(reader.IsDBNull(1));
    }
}
