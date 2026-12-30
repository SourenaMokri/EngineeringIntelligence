# Existing database and storage

This describes the schema encoded in repository scripts through migration 011, not a verified live database. Runtime registration is in `src/EngineeringIntelligence.Infrastructure/ServiceRegistration.cs`. PostgreSQL access uses a singleton vector-enabled `NpgsqlDataSource`; EF Core models only the response cache. See [architecture](architecture.md) for consuming services.

## Schema ownership and application

`database/init/001-create-vector-extension.sql` enables pgvector; `002-create-vector-documents.sql` creates legacy storage. Apply `database/migrations/003`–`011` in numeric order explicitly; API startup does not apply migrations. Docker mounts only `database/init/` for initial database creation. Migration 009 is not repeatable. Migration 010 validates and copies compatible legacy Titan V2 vectors into active `v1` without model calls. Migration 011 is an idempotent EF-generated cache script tracked in `__EFMigrationsHistory`. Operational details: `database/migrations/README.md` and `docs/section-3.11/README.md`, `docs/section-3.12/README.md`.

## Tables and relationships

All application tables are in `public`; timestamps are timezone-aware. PK means primary key; FK means database foreign key.

| Table | Key, important columns and purpose |
|---|---|
| `vector_documents` | PK `id text` (globally unique, not tenant-composite); `title`, `content`, nullable `embedding vector(1024)`, `tenant_id text`, object `metadata jsonb`, generated `search_vector tsvector`, `source_revision bigint`, creation/update timestamps. Source corpus and legacy vectors. Embedding becomes nullable in 009 for asynchronous indexing. |
| `embedding_versions` | PK `id uuid`; unique `version varchar(50)`; `model_id`, `dimensions`, `normalize`, `chunk_size`, `chunk_overlap`, `chunking_strategy`, `preprocessing_version`, `distance_metric`, `status`, `index_revision`, `created_at`, `activated_at`, `indexing_started_at`. Global version configuration. Status: Draft/Building/Ready/Active/Retired/Failed. |
| `versioned_embeddings` | PK `id uuid`; FK `embedding_version_id` → versions; `document_id text`, `chunk_id text`, `content_hash varchar(64)`, dimension-unconstrained `embedding vector`, `source_revision`, `content_snapshot`, timestamps. Unique `(embedding_version_id, chunk_id)`. Document/chunk IDs became text in 008; record/version IDs remain UUID. |
| `embedding_corpus_revision` | Singleton PK `id integer` constrained to 1; `revision bigint`. Tracks source changes for release/evaluation freshness. |
| `embedding_document_manifests` | Composite PK `(embedding_version_id, document_id)`; FKs → versions and source documents (document deletion cascades); `source_revision`, positive `chunk_count`. Records indexing completeness. |
| `embedding_reindex_jobs` | PK `id uuid`; FK `embedding_version_id` → versions; `tenant_id`, status (Queued/Running/Completed/Failed/Cancelled), cursor, processed/skipped/failed counts, passes, cancellation flag, lease owner/expiry, lifecycle timestamps and error. Durable worker state. |
| `embedding_failed_chunks` | Composite PK `(job_id, chunk_id)`; FK `job_id` → reindex jobs; `document_id`, `source_revision`, error. Chunk failure evidence. |
| `embedding_version_evaluations` | PK `id uuid`; FK `embedding_version_id` → versions; `tenant_id`, index/corpus revisions, dataset fingerprint, strategy, passed flag, JSONB gate configuration/report, evaluation run UUID and timestamp. Release evidence. |
| `embedding_version_switches` | PK `id uuid`; nullable FK `previous_version_id` and required FK `version_id` → versions; rollback flag and timestamp. Activation history. |
| `semantic_cache_generations` | PK `owner_hash varchar(64)`; `generation bigint`. Invalidation fence per cache owner. |
| `semantic_cache_entries` | PK `id uuid`; FK `owner_hash` → generations with delete restricted; `scope_hash`, generation, question/hash, nullable vector and dimensions, response, embedding version, generation model ID, prompt/cache versions, token counts, estimated cost `numeric(20,12)`, created/expiry/access timestamps, hit count. Version strings are cache context, not FKs to embedding versions. |
| `__EFMigrationsHistory` | PK `MigrationId`; `ProductVersion`; tracks the dedicated cache migration. |

`versioned_embeddings.document_id` is a logical join to `vector_documents.id`, not an FK; source deletion triggers remove its embeddings. Failed-chunk document IDs also have no document FK. Source tenant ownership propagates to versioned retrieval through joins; version definitions themselves are global.

## Indexes and database invariants

Every PK and declared UNIQUE constraint has its implicit unique index. Additional indexes:

| Table | Indexes beyond PK |
|---|---|
| `vector_documents` | `ix_vector_documents_embedding_hnsw`: HNSW cosine (`m=16`, `ef_construction=64`); B-tree `ix_vector_documents_tenant_id`; GIN `ix_vector_documents_metadata` using `jsonb_path_ops`; GIN `ix_vector_documents_search_vector`; B-tree `ix_documents_revision(source_revision,id)` |
| `embedding_versions` | Unique `version`; partial unique `ux_embedding_versions_active(status) WHERE status='Active'` permits at most one active version |
| `versioned_embeddings` | Unique version/chunk pair; B-tree `ix_versioned_embeddings_version(embedding_version_id)`, `ix_versioned_embeddings_document(document_id)`; lifecycle code creates per-version partial HNSW expression indexes on `embedding::vector(dimensions)` with cosine operators (see `PostgresEmbeddingIndexStore.cs`, `EnsureIndexAsync` vicinity) |
| `embedding_reindex_jobs` | Partial unique `ux_reindex_live_job(embedding_version_id,tenant_id)` for Queued/Running jobs |
| `semantic_cache_entries` | Unique `(scope_hash,question_hash)`; B-trees `(owner_hash,generation)`, `(scope_hash,embedding_version,dimensions,expires_at)`, `expires_at`; no vector ANN index in the cache migration |

Migration 009 triggers freeze embedding configuration once indexing starts, validate vector dimensions/nonzero magnitude and normalization, advance index revisions, and advance corpus/source revisions when source fields change. Version dimensions/chunk overlap/status have checks. Legacy vectors must be nonzero; metadata must be a JSON object. Cache checks enforce lifetime, lengths, nonnegative usage/cost/hits, and vector dimensions of 256/512/1024 (or null vector with zero dimensions).

## Query and storage implementations

Under `src/EngineeringIntelligence.Infrastructure/`:

- `Embeddings/PostgresVectorStore.cs`: tenant-scoped parameterized upsert/count/search, JSONB containment filters, cosine distance (`<=>`), transaction-local HNSW settings. Cross-tenant ID conflicts cannot transfer ownership.
- `KeywordSearch/PostgresKeywordRetriever.cs`: English `websearch_to_tsquery`, stored content-only `search_vector`, `ts_rank_cd`, stable ID tie ordering.
- `Embeddings/PostgresVersionedEmbeddingRepository.cs`: profile-specific chunk vectors and snapshot text, joined to source ownership/metadata; versioned keyword ranking computes TSVECTOR from chunk snapshots.
- `Embeddings/PostgresEmbeddingVersionRepository.cs` and partial `PostgresEmbeddingIndexStore.cs`: version metadata, source changes, manifests, leased jobs, evaluations, index creation and switching.
- `SemanticCaching/SemanticCacheDbContext.cs`, `Migrations/`: authoritative EF cache model; `PostgresSemanticCacheRepository.cs` implements cosine candidates, scoped writes, generation fencing and expiry cleanup. `RedisExactResponseCache.cs` provides exact entries with TTL.

Conversations (`Conversations/InMemoryConversationStore.cs`), background chat queue/results (`Jobs/AiJobQueue.cs`, `AiJobStore.cs`), basic chat cache (`Caching/ChatCacheService.cs`) and Core `Accounting/AiUsageLedger.cs` are process-local, not SQL tables. Evaluation datasets and prompts are files. Redis and PostgreSQL have named local Compose volumes; persistence of Redis does not make process-local stores durable.
