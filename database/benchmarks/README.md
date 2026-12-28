# Section 3.5: HNSW verification and benchmarks

These are explicit psql scripts, not application startup tasks. They operate only in
`vector_search_benchmark`; application rows are never copied, changed or deleted.
Use the local Compose database or a disposable development database. The 20,000-row
run needs disk/memory headroom (about 263 MB including the HNSW index in the run below).

## Application migration

The repository uses ordered SQL scripts, not EF migrations. For an existing database,
apply `database/migrations/003-vector-documents-hnsw.up.sql` manually. New empty Compose
volumes first run `database/init/001...` and `002...`; then apply the migration. Never
delete a populated volume to rerun initialization.

From the repository root in PowerShell:

```powershell
Get-Content database/migrations/003-vector-documents-hnsw.up.sql -Raw |
    docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
```

Rollback removes only the application HNSW index:

```powershell
Get-Content database/migrations/003-vector-documents-hnsw.down.sql -Raw |
    docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
```

The migration checks pgvector >= 0.5.0 and the existing vector(1024) schema before
creating `ix_vector_documents_embedding_hnsw` with cosine operator class, m=16 and
ef_construction=64. It is idempotent and transactional. A regular CREATE INDEX can
block writes while building; schedule it appropriately for a populated deployment.
It does not modify documents or call an embedding model. Local verification found
pgvector 1.0.0, vector(1024), and six application documents before and after migration.
1024 is within pgvector's 2000-dimensional limit for vector HNSW indexing. See the
[pgvector HNSW documentation](https://github.com/pgvector/pgvector#hnsw).

## Run scripts in order

```powershell
$scripts = @(
    '001-create-and-populate.sql',
    '002-exact-search.sql',
    '003-create-hnsw-index.sql',
    '004-indexed-search-and-recall.sql',
    '005-storage.sql'
)
foreach ($script in $scripts) {
    Get-Content (Join-Path database/benchmarks $script) -Raw |
        docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
    if ($LASTEXITCODE -ne 0) { throw "Benchmark failed: $script" }
}
```

With a remote database, run the same files using `psql -v ON_ERROR_STOP=1 -f <file>`
and supply credentials through your normal secure PostgreSQL configuration.

1. **001** creates a separate schema and derives dimensions from the actual application
   column typmod. A VOLATILE function creates a fresh independent random vector on
   every invocation: 20,000 documents and ten independent queries. Output checks
   distinct vector hashes. It intentionally refuses to reuse an existing schema.
2. **002** disables index/bitmap scans transaction-locally, saves exact top-10 IDs and
   scores for all ten queries, and saves EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) plans.
3. **003** creates the synthetic table's HNSW index and analyzes the table.
4. **004** runs ef_search 10, 40, 100 and 200 in transactions, saves approximate top-10
   results/plans, and reports mean/min Recall@10 and execution/buffer statistics.
   Recall is overlap with each query's saved exact top-10, divided by ten. It does
   not require approximate IDs to equal exact IDs. The natural planner is not forced
   to choose HNSW. A representative human-readable plan is also printed.
5. **005** reports table, TOAST, HNSW, all-index and total storage sizes.

Capture output and saved plans before cleanup. To rerun a fresh population, clean
the benchmark schema first. Cleanup is explicit and names only benchmark objects:

```powershell
Get-Content database/benchmarks/999-cleanup.sql -Raw |
    docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
```

Cleanup does not drop the vector extension, application index/table or database. It
does not use DROP SCHEMA CASCADE; unexpected objects cause rollback instead.

## Verify actual index usage

Index existence alone is insufficient. Inspect EXPLAIN for an **Index Scan using
ix_benchmark_documents_embedding_hnsw** and an Order By on the `<=>` distance operator.
Script 004's `all_plans_used_hnsw` is derived from the saved EXPLAIN plans, not pg_indexes.
The SQL keeps `ORDER BY embedding <=> ... ASC LIMIT ...`; it does not sort by `1-distance`.

For application data, use the same SELECT/WHERE/ORDER BY/LIMIT shape as the repository
inside a transaction, with a representative parameter/vector and ef_search:

```sql
BEGIN;
SELECT set_config('hnsw.ef_search', '40', true);
EXPLAIN (ANALYZE, BUFFERS)
SELECT id, title, content,
       1 - (embedding <=> (SELECT embedding FROM vector_documents WHERE tenant_id = 'tenant-a' LIMIT 1)) AS score
FROM vector_documents
WHERE tenant_id = 'tenant-a' AND metadata @> '{}'::jsonb
ORDER BY embedding <=> (SELECT embedding FROM vector_documents WHERE tenant_id = 'tenant-a' LIMIT 1) ASC
LIMIT 10;
ROLLBACK;
```

This example obtains a stored vector inside PostgreSQL without printing it; for a
real plan study use representative embeddings and the same optional minimum-score
predicate as production. Tiny tables can correctly choose a sequential scan.
Discouraging sequential scans is useful to test index eligibility, but cannot prove
that the natural production plan uses HNSW or that it is faster.

## Executed local run (2026-12-28)

pgvector 1.0.0; 20,000 distinct random vectors of 1024 dimensions; ten independent
queries; m=16, ef_construction=64. Exact mean execution time was **84.362 ms**.

| ef_search | Mean execution ms | Mean Recall@10 | Minimum Recall@10 | HNSW in all ten natural plans |
|---:|---:|---:|---:|:---:|
| 10 | 1.488 | 0.04 | 0.00 | Yes |
| 40 | 2.604 | 0.18 | 0.00 | Yes |
| 100 | 5.228 | 0.33 | 0.10 | Yes |
| 200 | 7.896 | 0.49 | 0.30 | Yes |

HNSW build took about 50.9 seconds. PostgreSQL reported that its graph exceeded
maintenance_work_mem during the build. Main table fork was 1024 kB; table including
TOAST 107 MB; HNSW index 156 MB; table plus all indexes 263 MB.

These are single local synthetic measurements, affected by cache, load and hardware;
they are not production latency targets. Uniform random high-dimensional data has
low recall here, even at ef=200. This demonstrates a speed/recall trade-off, not a
claim that the default ef=40 meets an application accuracy target. Real engineering
documents need their own quality/performance evaluation. The six-row application
table naturally used a sequential scan; only the benchmark plans demonstrated actual
HNSW use in this run. No application document or embedding was regenerated.

The rollback, reapplication and repeated application of the application migration
were also verified locally. Script 999 was executed after recording the results:
the benchmark schema was removed, the application HNSW index remained, and all six
application documents were preserved.

## Automated database integration tests

Normal tests remain database/AWS independent. Set `VECTOR_DATABASE_TEST_CONNECTION`
to a development PostgreSQL connection string with pgvector installed and permission
to create schemas, then run:

```powershell
dotnet test tests/EngineeringIntelligence.IntegrationTests --configuration Release --filter FullyQualifiedName~PostgresVectorSearchTests
```

The ten database tests create and remove only GUID-named `vector_search_tests_*` schemas. They
verify ordering, filtering, empty results, ef_search inside the query transaction,
and commit/rollback isolation (ef_search and iterative_scan) on a one-connection pool with pool reset deliberately
disabled. They also verify metrics/traces and HNSW plan eligibility without asserting
that approximate search returns the exact same IDs as exact search. Without the
environment variable they report explicit skips. They never call Bedrock.
