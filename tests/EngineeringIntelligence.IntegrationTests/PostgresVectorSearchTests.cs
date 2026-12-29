using System.Diagnostics;
using System.Diagnostics.Metrics;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Pgvector;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VECTOR_DATABASE_TEST_CONNECTION")))
            Skip = "Set VECTOR_DATABASE_TEST_CONNECTION to opt in to isolated-schema PostgreSQL/pgvector tests.";
    }
}

public sealed partial class PostgresVectorSearchTests : IAsyncLifetime
{
    private readonly string _schema = "vector_search_tests_" + Guid.NewGuid().ToString("N");
    private NpgsqlDataSource _admin = null!;
    private NpgsqlDataSource _source = null!;
    private readonly TestTenantContext _tenant = new();

    public async Task InitializeAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("VECTOR_DATABASE_TEST_CONNECTION")!;
        _admin = NpgsqlDataSource.Create(connectionString);
        await using var create = _admin.CreateCommand($"""
            CREATE SCHEMA "{_schema}";
            CREATE TABLE "{_schema}".vector_documents
                (id text PRIMARY KEY, title text NOT NULL, content text NOT NULL, embedding vector(1024) NOT NULL,
                 created_at timestamptz DEFAULT now(), updated_at timestamptz DEFAULT now(),
                 tenant_id text NOT NULL, metadata jsonb NOT NULL DEFAULT jsonb_build_object(),
                 search_vector tsvector GENERATED ALWAYS AS (to_tsvector('english'::regconfig, coalesce(content, ''))) STORED,
                 CONSTRAINT metadata_is_object CHECK (jsonb_typeof(metadata) = 'object'),
                 CONSTRAINT embedding_nonzero CHECK (vector_norm(embedding) > 0));
            CREATE INDEX test_vector_hnsw ON "{_schema}".vector_documents USING hnsw (embedding vector_cosine_ops)
                WITH (m = 16, ef_construction = 64);
            CREATE INDEX test_keyword_gin ON "{_schema}".vector_documents USING gin (search_vector);
            """);
        await create.ExecuteNonQueryAsync();
        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            SearchPath = _schema + ",public",
            MaxPoolSize = 1,
            // Deliberately disable pool reset: it must not mask a leaked session setting.
            NoResetOnClose = true
        };
        var builder = new NpgsqlDataSourceBuilder(settings.ConnectionString);
        builder.UseVector();
        _source = builder.Build();
    }

    public async Task DisposeAsync()
    {
        if (_source is not null) await _source.DisposeAsync();
        if (_admin is not null)
        {
            // Only this test instance's newly-created, GUID-named schema is removed.
            await using var drop = _admin.CreateCommand($"DROP SCHEMA IF EXISTS \"{_schema}\" CASCADE");
            await drop.ExecuteNonQueryAsync();
            await _admin.DisposeAsync();
        }
    }

    private PostgresVectorStore Store(int efSearch = 40) => new(_source, _tenant,
        Options.Create(new VectorSearchOptions { HnswEfSearch = efSearch }), NullLogger<PostgresVectorStore>.Instance);

    private static float[] Vector(float a, float b)
    {
        var vector = new float[1024];
        vector[0] = a;
        vector[1] = b;
        return vector;
    }

    [PostgresFact]
    public async Task Search_OrdersScoresAndSupportsMinimumSimilarity()
    {
        var store = Store();
        foreach (var (id, a, b) in new[] { ("same", 1f, 0f), ("orthogonal", 0f, 1f), ("opposite", -1f, 0f) })
            await store.UpsertAsync(new VectorDocument(id, "title", "content", Vector(a, b), "tenant-a"), CancellationToken.None);
        var results = await store.SearchAsync(Vector(1, 0), 3, null, CancellationToken.None);
        Assert.InRange(results.Count, 1, 3);
        Assert.Equal(results.OrderByDescending(x => x.Score).Select(x => x.Score), results.Select(x => x.Score));
        var filtered = await store.SearchAsync(Vector(1, 0), 3, 0.5, CancellationToken.None);
        Assert.NotEmpty(filtered);
        Assert.All(filtered, row => Assert.InRange(row.Score, 0.5, 1));
        Assert.Equal(3, await store.CountAsync(CancellationToken.None));
    }

    [PostgresFact]
    public async Task Search_HandlesEmptyAndNoMatchingResults()
    {
        var store = Store();
        Assert.Empty(await store.SearchAsync(Vector(1, 0), 3, null, CancellationToken.None));
        await store.UpsertAsync(new VectorDocument("orthogonal", "", "", Vector(0, 1), "tenant-a"), CancellationToken.None);
        Assert.Empty(await store.SearchAsync(Vector(1, 0), 3, 0.5, CancellationToken.None));
    }

    [PostgresFact]
    public async Task Search_SetsEffectiveEfSearchInsideTransactionAndRestoresSessionAfterCommit()
    {
        var store = Store(10);
        await store.UpsertAsync(new VectorDocument("id", "", "", Vector(1, 0), "tenant-a"), CancellationToken.None);
        await using (var prepare = _source.CreateCommand("""
            SET hnsw.ef_search = 13;
            SET hnsw.iterative_scan = off;
            ALTER TABLE vector_documents RENAME TO backing_documents;
            CREATE TABLE observed_settings (value integer, mode text);
            CREATE FUNCTION capture_ef(value vector) RETURNS vector LANGUAGE plpgsql VOLATILE AS $$
            BEGIN
                INSERT INTO observed_settings VALUES (current_setting('hnsw.ef_search')::integer, current_setting('hnsw.iterative_scan'));
                RETURN value;
            END $$;
            CREATE VIEW vector_documents AS SELECT id,title,content,capture_ef(embedding) AS embedding,tenant_id,metadata FROM backing_documents;
            """))
            await prepare.ExecuteNonQueryAsync();

        foreach (var (configured, topK, effective) in new[] { (40, 3, 40), (10, 50, 50), (100, 3, 100) })
        {
            await using (var clear = _source.CreateCommand("TRUNCATE observed_settings"))
                await clear.ExecuteNonQueryAsync();
            await Store(configured).SearchAsync(Vector(1, 0), topK, null, CancellationToken.None);
            await using (var observed = _source.CreateCommand("SELECT min(value), max(value), count(*), min(mode), max(mode) FROM observed_settings"))
            await using (var reader = await observed.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal(effective, reader.GetInt32(0));
                Assert.Equal(effective, reader.GetInt32(1));
                Assert.True(reader.GetInt64(2) > 0);
                Assert.Equal("strict_order", reader.GetString(3));
                Assert.Equal("strict_order", reader.GetString(4));
            }
            await using var baseline = _source.CreateCommand("SELECT current_setting('hnsw.ef_search')");
            Assert.Equal("13", await baseline.ExecuteScalarAsync());
            await using var mode = _source.CreateCommand("SELECT current_setting('hnsw.iterative_scan')");
            Assert.Equal("off", await mode.ExecuteScalarAsync());
        }
    }

    [PostgresFact]
    public async Task FailedSearch_RollsBackLocalSettingOnSamePooledConnection()
    {
        var store = Store(100);
        await store.UpsertAsync(new VectorDocument("id", "", "", Vector(1, 0), "tenant-a"), CancellationToken.None);
        await using (var baseline = _source.CreateCommand("SET hnsw.ef_search = 13; SET hnsw.iterative_scan = off"))
            await baseline.ExecuteNonQueryAsync();
        await Assert.ThrowsAsync<PostgresException>(() => store.SearchAsync([1, 0], 3, null, CancellationToken.None));
        await using var check = _source.CreateCommand("SELECT current_setting('hnsw.ef_search')");
        Assert.Equal("13", await check.ExecuteScalarAsync());
        await using var mode = _source.CreateCommand("SELECT current_setting('hnsw.iterative_scan')");
        Assert.Equal("off", await mode.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task Explain_DemonstratesHnswEligibilityWhenSequentialScanIsDiscouraged()
    {
        await using var connection = await _source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var setting = new NpgsqlCommand("SET LOCAL enable_seqscan = off", connection, transaction))
            await setting.ExecuteNonQueryAsync();
        await using var explain = new NpgsqlCommand("EXPLAIN (FORMAT JSON) SELECT id FROM vector_documents ORDER BY embedding <=> @query ASC LIMIT 3", connection, transaction);
        explain.Parameters.AddWithValue("query", new Pgvector.Vector(Vector(1, 0)));
        var plan = (string)(await explain.ExecuteScalarAsync())!;
        Assert.Contains("test_vector_hnsw", plan);
        // This verifies eligibility only, not the natural planner's choice or performance.
        await transaction.RollbackAsync();
    }

    [PostgresFact]
    public async Task Telemetry_SeparatesDatabaseRequestsResultsErrorsAndCancellation()
    {
        var measurements = new List<(string Name, double Value)>();
        var activities = new List<Activity>();
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == AiTelemetry.Name && instrument.Name.StartsWith("ai.vector.search.", StringComparison.Ordinal))
                listener.EnableMeasurementEvents(instrument);
        };
        meter.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            Assert.All(tags.ToArray(), tag => Assert.Contains(tag.Key, new[] { "status", "filters_applied" }));
            measurements.Add((instrument.Name, value));
        });
        meter.SetMeasurementEventCallback<double>((instrument, value, tags, _) => measurements.Add((instrument.Name, value)));
        meter.Start();
        using var traces = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AiTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => { if (activity.OperationName == "ai.vector.search") activities.Add(activity); }
        };
        ActivitySource.AddActivityListener(traces);
        var store = Store();
        await store.SearchAsync(Vector(1, 0), 3, null, CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("id", "private", "private", Vector(1, 0), "tenant-a", new DocumentMetadata(Department: "private")), CancellationToken.None);
        await store.SearchAsync(Vector(1, 0), 3, null, CancellationToken.None, new MetadataFilter(Department: "private"));
        await Assert.ThrowsAsync<PostgresException>(() => store.SearchAsync([1], 3, null, CancellationToken.None));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SearchAsync(Vector(1, 0), 3, null, cancelled.Token));
        Assert.Equal(4, measurements.Count(x => x.Name == "ai.vector.search.requests"));
        Assert.Single(measurements, x => x.Name == "ai.vector.search.errors");
        Assert.Equal(4, measurements.Count(x => x.Name == "ai.vector.search.duration"));
        Assert.Equal(new[] { 0d, 1d }, measurements.Where(x => x.Name == "ai.vector.search.results").Select(x => x.Value));
        Assert.Single(measurements, x => x.Name == "ai.vector.search.top_score");
        Assert.Equal(4, activities.Count);
        Assert.Contains(activities, x => x.GetTagItem("vector.filters.applied") is true && x.GetTagItem("vector.filters.count") is 1);
        Assert.Contains(activities, x => x.Status == ActivityStatusCode.Error);
        Assert.All(activities, activity => Assert.DoesNotContain(activity.TagObjects, tag => tag.Value?.ToString()?.Contains("private", StringComparison.Ordinal) == true));
    }

    [PostgresFact]
    public async Task MetadataFilters_UseContainmentAndAllTagsWithMinimumScore()
    {
        var store = Store();
        await store.UpsertAsync(new VectorDocument("prod", "", "", Vector(1, 0), "tenant-a",
            new DocumentMetadata(Department: "Engineering", Environment: "prod", Technology: "PostgreSQL", Tags: ["aws", "sql"])), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("dev", "", "", Vector(1, 0), "tenant-a",
            new DocumentMetadata(Department: "Engineering", Environment: "dev", Tags: ["aws"])), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("empty", "", "", Vector(1, 0), "tenant-a"), CancellationToken.None);
        await store.UpsertAsync(new VectorDocument("low", "", "", Vector(0, 1), "tenant-a",
            new DocumentMetadata(Department: "Engineering", Environment: "prod", Tags: ["aws", "sql"])), CancellationToken.None);

        Assert.Equal(4, (await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None)).Count);
        Assert.Equal(3, (await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None, new MetadataFilter(Department: "Engineering"))).Count);
        Assert.Equal(2, (await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None, new MetadataFilter(Department: "Engineering", Environment: "prod"))).Count);
        Assert.Equal(2, (await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None, new MetadataFilter(Tags: ["sql", "aws"]))).Count);
        Assert.Empty(await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None, new MetadataFilter(Tags: ["aws", "missing"])));
        Assert.Empty(await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None, new MetadataFilter(Department: "Sales")));
        Assert.Equal(4, (await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None, new MetadataFilter(Department: null, Tags: []))).Count);
        var match = Assert.Single(await store.SearchAsync(Vector(1, 0), 10, 0.5, CancellationToken.None,
            new MetadataFilter(Department: "Engineering", Environment: "prod", Tags: ["sql", "aws"])));
        Assert.Equal("PostgreSQL", match.Metadata!.Technology);
        await using var json = _source.CreateCommand("SELECT metadata::text FROM vector_documents WHERE id='empty'");
        Assert.Equal("{}", await json.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task TenantIsolation_PreventsCrossTenantReadsCountsAndUpserts()
    {
        var store = Store();
        await store.UpsertAsync(new VectorDocument("owned", "original", "", Vector(1, 0), "tenant-a"), CancellationToken.None);
        _tenant.TenantId = "tenant-b";
        Assert.Empty(await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None));
        Assert.Equal(0, await store.CountAsync(CancellationToken.None));
        await Assert.ThrowsAsync<DocumentConflictException>(() => store.UpsertAsync(new VectorDocument("owned", "replacement", "", Vector(1, 0), "tenant-b"), CancellationToken.None));
        await Assert.ThrowsAsync<DocumentConflictException>(() => store.UpsertAsync(new VectorDocument("spoofed", "", "", Vector(1, 0), "tenant-a"), CancellationToken.None));
        await store.UpsertAsync(new VectorDocument("other", "", "", Vector(1, 0), "tenant-b"), CancellationToken.None);
        Assert.Equal(1, await store.CountAsync(CancellationToken.None));
        _tenant.TenantId = "tenant-a";
        Assert.Equal(1, await store.CountAsync(CancellationToken.None));
        Assert.Equal("original", Assert.Single(await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None)).Title);
        await store.UpsertAsync(new VectorDocument("owned", "updated", "", Vector(1, 0), "tenant-a"), CancellationToken.None);
        Assert.Equal("updated", Assert.Single(await store.SearchAsync(Vector(1, 0), 10, null, CancellationToken.None)).Title);
    }

    [PostgresFact]
    public async Task MetadataSerialization_OmitsNullsAndDatabaseEnforcesObjectAndTenant()
    {
        var store = Store();
        await store.UpsertAsync(new VectorDocument("id", "", "", Vector(1, 0), "tenant-a", new DocumentMetadata(DocumentType: "runbook")), CancellationToken.None);
        await using (var json = _source.CreateCommand("SELECT metadata::text FROM vector_documents WHERE id='id'"))
        {
            using var document = System.Text.Json.JsonDocument.Parse((string)(await json.ExecuteScalarAsync())!);
            Assert.Equal("runbook", document.RootElement.GetProperty("documentType").GetString());
            Assert.Single(document.RootElement.EnumerateObject());
        }
        await using (var invalid = _source.CreateCommand("UPDATE vector_documents SET metadata='[]'::jsonb WHERE id='id'"))
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => invalid.ExecuteNonQueryAsync())).SqlState);
        await using (var missingTenant = _source.CreateCommand("INSERT INTO vector_documents (id,title,content,embedding) VALUES ('missing','','',@vector)"))
        {
            missingTenant.Parameters.AddWithValue("vector", new Pgvector.Vector(Vector(1, 0)));
            Assert.Equal("23502", (await Assert.ThrowsAsync<PostgresException>(() => missingTenant.ExecuteNonQueryAsync())).SqlState);
        }
    }

    [PostgresFact]
    public async Task MetadataMigration_PreservesLegacyVectorsAndGuardsDestructiveRollback()
    {
        await using (var legacy = _source.CreateCommand("""
            ALTER TABLE vector_documents DROP COLUMN tenant_id;
            ALTER TABLE vector_documents DROP COLUMN metadata;
            INSERT INTO vector_documents (id,title,content,embedding) VALUES ('legacy','title','content',@embedding);
            """))
        {
            legacy.Parameters.AddWithValue("embedding", new Pgvector.Vector(Vector(1, 0)));
            await legacy.ExecuteNonQueryAsync();
        }
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EngineeringIntelligence.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        var migrationDirectory = Path.Combine(directory.FullName, "database", "migrations");
        var up = (await File.ReadAllTextAsync(Path.Combine(migrationDirectory, "004-vector-document-metadata.up.sql")))
            .Replace("public.", $"\"{_schema}\".", StringComparison.Ordinal);
        var down = (await File.ReadAllTextAsync(Path.Combine(migrationDirectory, "004-vector-document-metadata.down.sql")))
            .Replace("public.", $"\"{_schema}\".", StringComparison.Ordinal);
        await using (var apply = _source.CreateCommand(up)) await apply.ExecuteNonQueryAsync();
        await using (var repeat = _source.CreateCommand(up)) await repeat.ExecuteNonQueryAsync();
        await using (var verify = _source.CreateCommand("SELECT tenant_id,metadata::text,embedding FROM vector_documents WHERE id='legacy'"))
        await using (var reader = await verify.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal("tenant-a", reader.GetString(0));
            Assert.Equal("{}", reader.GetString(1));
            Assert.Equal(Vector(1, 0), reader.GetFieldValue<Pgvector.Vector>(2).ToArray());
        }
        await Store().UpsertAsync(new VectorDocument("legacy", "title", "content", Vector(1, 0), "tenant-a",
            new DocumentMetadata(Department: "Engineering")), CancellationToken.None);
        await using (var connection = await _source.OpenConnectionAsync())
        {
            await using var reject = new NpgsqlCommand(down, connection);
            Assert.Equal("P0001", (await Assert.ThrowsAsync<PostgresException>(() => reject.ExecuteNonQueryAsync())).SqlState);
            await using var rollback = new NpgsqlCommand("ROLLBACK", connection);
            await rollback.ExecuteNonQueryAsync();
        }
        Assert.Equal("Engineering", Assert.Single(await Store().SearchAsync(Vector(1, 0), 3, null, CancellationToken.None)).Metadata!.Department);
        await Store().UpsertAsync(new VectorDocument("legacy", "title", "content", Vector(1, 0), "tenant-a"), CancellationToken.None);
        await using (var rollback = _source.CreateCommand(down)) await rollback.ExecuteNonQueryAsync();
        await using var preserved = _source.CreateCommand($"SELECT count(*), to_regclass('{_schema}.test_vector_hnsw') IS NOT NULL FROM vector_documents");
        await using var preservedReader = await preserved.ExecuteReaderAsync();
        Assert.True(await preservedReader.ReadAsync());
        Assert.Equal(1, preservedReader.GetInt64(0));
        Assert.True(preservedReader.GetBoolean(1));
    }
}
