# Section 3.11: Embedding versioning and re-indexing

The controller API remains at `http://localhost:5000`. Versioning extends the
existing semantic, keyword, hybrid, reranking and Section 3.10 evaluation services.
It reuses Npgsql, Bedrock clients, resilience, concurrency limits and OpenTelemetry.
There is no EF Core DbContext, pre-existing chunker, authentication, or checked-in
Grafana provisioning. Management/comparison routes are Development only, including
OpenAPI discovery. Keep this development API off untrusted networks.

## Migrations

Stop the API for initial migration and retain the PostgreSQL volume. Migrations
through 005 and pgvector must already exist. Verify effective configuration,
including environment overrides, before 010. The inspected legacy configuration is
Titan V2 `amazon.titan-embed-text-v2:0`, 1024 dimensions, normalized, with embedding
input `title + "\n" + content`. Stored vectors have no model provenance; dimensions
and magnitude cannot prove the model. If legacy model/input preparation differed,
do not run 010 unchanged; register the verified legacy configuration explicitly.

From the repository root:

```powershell
$migrations = @(
  '006-embedding-versions.up.sql',
  '007-versioned-embeddings.up.sql',
  '008-versioned-embedding-text-identifiers.up.sql',
  '009-embedding-index-lifecycle.up.sql',
  '010-register-existing-v1.up.sql'
)
foreach ($migration in $migrations) {
  Get-Content "database/migrations/$migration" -Raw |
    docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
  if ($LASTEXITCODE -ne 0) { throw "Migration failed: $migration" }
}
```

Skip already-applied migrations. 009 is applied **once**; 010 can be repeated.
010 rejects incompatible dimensions/magnitudes/input lengths, a conflicting v1
configuration, or another active version. It copies compatible existing vectors
and hashes into v1 without Bedrock calls. IDs, metadata and legacy vectors remain.
008 converts document/chunk UUID values to equivalent text; record/version IDs stay
UUID. v1 keeps each original document ID as its chunk ID.

009 makes the legacy vector column nullable: new documents after a dimension switch
need no extra 1024-vector. Do not disable versioning after ingesting source-only
documents; the legacy path cannot search those new rows. 009/010 down scripts refuse
to discard durable history. Use version rollback or a data-preserving restore plan.
ALTER TABLE and initial HNSW creation take locks; schedule migration accordingly.

## Configuration

After migration, explicitly enable the module:

```powershell
$env:EmbeddingVersioning__Enabled = 'true'
dotnet run --project src/EngineeringIntelligence.Api --launch-profile http
```

The existing http launch profile uses Development and port 5000. Defaults are
BatchSize=25, Concurrency=2, PollSeconds=2, LeaseSeconds=180 and
MaxReconciliationPasses=20. RequiredStrategies defaults to semantic, hybrid and
reranked. Existing RetrievalQualityGates configure recall, MRR, NDCG, p95 latency
and allowed NDCG regression. Changing gate configuration requires re-evaluation.
The default 500ms p95 limit can reject real Bedrock requests; configure a documented
release SLO suitable for your deployment.

Enabled startup does not enqueue a full re-index. The worker only processes jobs
explicitly submitted through management or incremental jobs from document ingestion.
Previously authorized jobs resume after restart/lease expiry. Full live builds and
version comparisons incur usage and are manual; automated tests mock Bedrock.

## Postman workflow

Import `postman/Section-3.11.postman_collection.json`. baseUrl is
`http://localhost:5000`; Lab:TenantId supplies the trusted Development tenant.
No tenant override header/body field is accepted.

1. GET `/api/embedding-versions` and `/api/embedding-versions/active`: verify v1.
2. POST `/api/embedding-versions` (201; duplicate version 409):

   ```json
   {
     "version":"v2", "modelId":"amazon.titan-embed-text-v2:0",
     "dimensions":512, "normalize":true, "chunkSize":1000, "chunkOverlap":100,
     "chunkingStrategy":"FixedCharacters", "preprocessingVersion":"TitleContentV1",
     "distanceMetric":"Cosine"
   }
   ```

3. POST `/api/embedding-versions/v2/reindex`, body `{"resume":true}` (202).
   This is the manual paid operation. Use `{"cancel":true}` to durably cancel;
   submit `{"resume":true}` later to retry/resume failed/cancelled work.
4. Poll GET `/api/embedding-versions/v2/progress` until Completed/Ready. Failed
   chunk IDs, source revisions and sanitized error types are persisted.
5. POST `/api/evaluation/retrieval/compare-versions`:

   ```json
   {
     "baselineVersion":"v1", "candidateVersion":"v2",
     "datasetId":"local-documents-v1",
     "strategies":["semantic","hybrid","reranked"], "topK":3
   }
   ```

   One dataset is loaded for both versions. Existing strategies and calculations
   compare Precision@K, Recall@K, Hit@K, MRR, NDCG and latency. Reports include
   index/corpus revisions and are persisted per version, tenant and strategy.
   Partial hybrid responses and reranking fallback remain invalid for evaluation.
   Changes during evaluation return 409; reconcile and repeat comparison.
6. POST `/api/embedding-versions/v2/activate` with no body. This returns 409 unless
   the version is Ready, every document has its expected fresh chunks, dimensions
   are valid, no current failures/live jobs remain, and every required strategy
   passed for the current revisions and gate configuration.
7. Continue using existing semantic/keyword/hybrid/rerank endpoints. Metadata and
   trusted tenant filters apply before ranking. One profile is pinned across a
   retrieval operation, including both hybrid branches. Switching cannot send an
   old query vector to a new dimension. Evaluation still uses document IDs such as
   doc-001 even when the version has multiple chunks per document.
8. For rollback after document changes, re-index retired v1, compare with v1 as
   candidate, then POST `/api/embedding-versions/v1/rollback`. Freshness and release
   evidence are required again; the previous version remains available throughout.

## Consistency and durability

Database triggers freeze configuration after indexing starts and validate vector
dimensions/magnitude against the version. Titan V2 256/512/1024, cosine distance,
TitleContentV1, WholeDocument and FixedCharacters are supported. Chunk size/overlap
use UTF-16 characters with surrogate pairs intact. New chunk IDs are deterministic
text derived from document ID and ordinal; no identifier mapping table is added.
Hashes cover actual prepared embedding input, including title and whitespace, and
are compared only within the same immutable version.

The worker follows the existing BackgroundService/scoped-service pattern. PostgreSQL
jobs use SKIP LOCKED claims, renewed leases, fenced owners, bounded parallelism,
independent pooled connections and stable ordinal document cursors. A crash repeats
uncheckpointed work safely. Reconciliation catches edits behind the cursor. Commit
checks the current source revision and lease, discards stale results, atomically
replaces obsolete chunks and records expected chunk counts. Deletion triggers remove
versioned chunks/manifests. Failed jobs require explicit inspection and resume.

Ingestion atomically commits source updates and an active-version incremental job.
It returns 202 with Status=Queued while versioning is enabled; poll progress before
expecting updated search content. Retired versions are retained and explicitly
synchronized before rollback. A corpus revision lock and ordered version locks
serialize activation, source changes and manifest commits.

Re-index jobs ensure version/dimension-specific expression HNSW cosine indexes.
Index creation runs outside job-row/corpus locks so the lease can renew during a
long build. Configure the connection pool above worker concurrency to leave room
for heartbeats and foreground retrieval (the existing default is 50 connections).
Queries use the same cast and version predicate. Small corpora may use a sequential
scan; filtered ANN recall is not guaranteed.

## Verification and observability

```powershell
docker exec ai-vector-db psql -U ai_user -d ai_engineering -c "\d public.versioned_embeddings"
docker exec ai-vector-db psql -U ai_user -d ai_engineering -c "SELECT version,dimensions,status,index_revision FROM embedding_versions;"
docker exec ai-vector-db psql -U ai_user -d ai_engineering -c "SELECT id,status,processed,skipped,failed,passes FROM embedding_reindex_jobs;"
docker exec ai-vector-db psql -U ai_user -d ai_engineering -c "SELECT job_id,chunk_id,source_revision,error FROM embedding_failed_chunks;"
```

Verify repeated builds skip unchanged inputs, changes during a build reconcile,
deletions disappear, failed gates block activation, v1 serves while v2 builds, and
rollback waits for synchronization. Restart during a job and wait for lease expiry;
it must resume from durable progress.

Existing OTLP exporters include embedding.reindex/ai.semantic.search spans and
ai.embedding.reindex.chunks (indexed/skipped/failed), ai.embedding.reindex.duration,
ai.embedding.reindex.claims and ai.embedding.version.switches metrics. Logs contain
job/version IDs and error types, excluding content/vectors. Transactional switch
history is in embedding_version_switches. There is no local Grafana provisioning
to update; these instruments use the existing pipeline for the external stack.

```powershell
dotnet build EngineeringIntelligence.slnx --configuration Release
# Supply from your local secret source; do not commit or print credentials.
$env:VECTOR_DATABASE_TEST_CONNECTION = 'Host=127.0.0.1;Port=5433;Database=ai_engineering;Username=ai_user;Password=<local-password>'
dotnet test EngineeringIntelligence.slnx --configuration Release
```

PostgreSQL tests create isolated GUID-named schemas. The optional live evaluation
test remains disabled unless RUN_LIVE_RETRIEVAL_TESTS is explicitly set. This module
adds no semantic caching or RAG generation.

Verified in Release: 355 unit tests, 155 non-database integration tests and all 38
isolated-schema PostgreSQL tests passed (548 total). The opt-in live Bedrock test
was skipped. Both Section 3.10 and Section 3.11 Postman collections parsed as valid
JSON; live Postman execution, Bedrock re-indexing and Grafana delivery remain
unverified. Use the IPv4 loopback address above if local hostname resolution stalls.
