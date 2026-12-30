# Vector document migrations

Section 3.12 adds `011-semantic-response-cache.up.sql`, generated from the dedicated
SemanticCacheDbContext EF Core migration. Apply after the Section 3.11 migrations;
an active embedding version is required for caching. The script is idempotent and
records the EF migration history. It creates only cache entries/generations and
does not modify retrieval vectors or invoke Bedrock. See
[the Section 3.12 guide](../../docs/section-3.12/README.md) for SQL/EF commands and
cache-version precautions before restoring/recreating cache storage.

Run these SQL migrations explicitly, in order, after the existing `database/init`
scripts. They never run automatically during application startup. Do not remove or
recreate the PostgreSQL volume.

| Migration | Responsibility |
|---|---|
| `003-vector-documents-hnsw.up.sql` | HNSW cosine index on the existing vector(1024) column |
| `004-vector-document-metadata.up.sql` | Tenant ownership, JSONB metadata and filtering indexes |
| `005-keyword-search.up.sql` | Stored English TSVECTOR from content, plus GIN full-text index |
| `006-embedding-versions.up.sql` | Embedding version metadata, lifecycle constraints and at most one Active version |
| `007-versioned-embeddings.up.sql` | Version-linked pgvector embeddings, unique version/chunk pairs and lookup indexes |
| `008-versioned-embedding-text-identifiers.up.sql` | Convert document/chunk identifiers to TEXT while preserving existing rows |
| `009-embedding-index-lifecycle.up.sql` | Revision tracking, immutable configuration, dimensions, durable jobs and release evidence |
| `010-register-existing-v1.up.sql` | Validate/copy compatible legacy vectors into v1 without model calls |

For Module 3.11 migration commands and verified legacy assumptions, see the
[Section 3.11 guide](../../docs/section-3.11/README.md). Apply 009 once; unlike
006/007/008/010 it is not a repeatable bootstrap script.

Migration 006 adds the `embedding_versions` table independently of existing vector
rows. The partial unique index `ux_embedding_versions_active` permits at most one
`Active` record while allowing multiple versions in other lifecycle states. Both
the table and index can be created repeatedly. The down migration removes an empty
table and refuses rollback while version records exist. Apply the up migration
explicitly after 005 using the same PostgreSQL migration procedure below.

Migration 007 adds `versioned_embeddings`, referencing `embedding_versions`, with
the requested UUID document/chunk keys and an unconstrained-dimension `VECTOR`
column. Apply 008 immediately after 007 to align document/chunk identifiers with
existing retrieval text IDs such as `doc-001`. The down
migration refuses to remove nonempty embedding storage. Roll back in reverse
order (008, 007, then 006) so foreign-key dependencies are respected.

Migration 008 converts only `document_id` and `chunk_id` to TEXT using their existing
values. Embedding record/version IDs remain UUID; vectors, hashes, timestamps,
indexes and constraints are preserved. No embeddings are deleted or regenerated,
and `vector_documents` is unchanged. Existing C# retrieval models, SQL mappings and
API/evaluation contracts already use strings. No identifier mapping is needed.
The down migration refuses rollback unless every identifier is canonical UUID text,
so identifiers such as `doc-001` cannot be lost or changed by a downgrade.

For Section 3.7, apply migration 005 after 004. It populates search_vector for legacy
rows automatically, without changing content, embeddings or metadata. Its separate
down migration removes only the new column/index. See
[the Section 3.7 guide](../../docs/section-3.7/README.md) for exact commands, seeding,
keyword retrieval, identifier behavior and EXPLAIN SQL.

For the existing local development container, from the repository root:

```powershell
Get-Content database/migrations/004-vector-document-metadata.up.sql -Raw |
    docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
```

For another database, use the same file with your securely configured psql connection:
`psql -v ON_ERROR_STOP=1 -f database/migrations/004-vector-document-metadata.up.sql`.

Migration 004 checks pgvector >= 0.8.0 before changing the schema. It backfills legacy
development documents to `tenant-a`, drops the temporary tenant default, and leaves
the metadata default as `{}`. The `metadata_is_object` constraint rejects arrays,
scalars and JSON null. It creates a B-tree tenant index and a GIN `jsonb_path_ops`
metadata index. Existing IDs, documents, embeddings, timestamps and HNSW index are
preserved. The script is transactional and can be applied again safely. Schedule
schema/index changes appropriately for a deployed database. For non-lab deployments,
review existing document ownership and supply a planned tenant mapping before using
the development backfill; do not assign production ownership by assumption.

The local migration was executed on pgvector 1.0.0. Before/after checks confirmed all
six documents and their embedding values were unchanged, the HNSW index remained,
all legacy rows had tenant-a/empty metadata, and tenant_id had no remaining default.
PostgreSQL accepted transaction-local `hnsw.iterative_scan = strict_order`.
Iterative scans were introduced in pgvector 0.8.0; pgvector 1.0 enables them by default
([pgvector release notes](https://github.com/pgvector/pgvector/blob/v1.0.0/CHANGELOG.md)).

`004-vector-document-metadata.down.sql` removes only the new columns/constraint/indexes,
and **refuses rollback** if any row has nonempty metadata or a tenant other than the
legacy tenant-a. This avoids silently discarding metadata or ownership boundaries.
Plan a data-preserving downgrade/restore for that case. The guarded rollback, repeated
up migration and vector/index preservation were tested in an isolated test schema;
the local application database remains on migration 004. Migration 003's separate
rollback removes only its HNSW index.

## Tenant context and DI

The API launch profile remains on port 5000 with Development environment.
`appsettings.Development.json` defines:

```json
"Lab": { "TenantId": "tenant-a" }
```

`DevelopmentTenantContext` reads this explicit configuration and refuses to resolve
a lab tenant outside Development, even if Lab:TenantId is configured. There is no
production fallback and no client-controlled tenant header/body field. A production
deployment must replace `ITenantContext` with a trusted authenticated tenant resolver;
until then semantic search/indexing fails closed before embedding generation.
This module does not implement authentication, PostgreSQL RLS or tenant provisioning.

The NpgsqlDataSource remains singleton. ITenantContext and PostgresVectorStore are
scoped to avoid capturing a future request-scoped authenticated tenant in a singleton.
Every current vector-store operation is scoped to the trusted tenant: search, count,
insert and update. There is no delete API/store method in this solution. Any future
delete must also require the tenant predicate. Document IDs remain globally unique;
upserts cannot change ownership, and conflicts with another tenant's ID return 409
without identifying that tenant. In-memory tests enforce the same ownership rules.

## Contracts and filter semantics

Old ingestion/search bodies remain valid. Ingestion optionally accepts `metadata`;
search optionally accepts `filters`. Search result objects add `metadata` (empty `{}`
for legacy documents). Tenant IDs are never accepted in either body or returned in
search results. TotalDocuments counts only the current tenant's documents, before
metadata/similarity filters. Reindexing replaces a document's metadata; omitting it
therefore replaces it with `{}`.

DocumentMetadata and MetadataFilter are separate contracts with optional department,
environment, category, documentType, technology, severity and tags fields. JSON is
camelCase with nulls omitted. Scalar values are exact/case-sensitive, must be nonblank
and at most 100 characters. Up to 20 nonblank tags are accepted, each at most 100
characters. No predefined enum vocabulary is assumed. Unsupported properties, wrong
value types, invalid values and attempts to supply tenantId return HTTP 400. These
limits are validated before embedding generation. Null fields and an empty tag list
are unrestricted. Multiple fields combine with AND, and all requested tags must be
present (tag order and duplicate requested tags do not affect containment).

SQL uses parameterized `tenant_id = @tenantId AND metadata @> @filters`, with `{}`
when no filter is active. Metadata parameters are explicitly NpgsqlDbType.Jsonb.
Minimum score, topK, cosine-distance ordering, dimension/nonzero-vector validation,
cancellation and pooling are retained. Filters are never embedded: indexing still
embeds title + newline + content, and searching embeds only the query.

## HNSW and observability

```json
"VectorSearch": {
  "HnswEfSearch": 40,
  "MaxTopK": 50,
  "HnswIterativeScan": "strict_order"
}
```

HnswIterativeScan accepts only `strict_order` or `off`, validated at startup. Relaxed
ordering is deliberately rejected to preserve the distance-ordering contract. Both
ef_search and iterative_scan use set_config(..., true) on the search connection and
transaction. Tests verify their values during the actual query and restoration after
commit/rollback with pool reset disabled. Iterative scanning improves filtered ANN
candidate exploration but does not guarantee perfect recall or topK results. Index
existence is still not proof of use: inspect EXPLAIN for the actual tenant/filter
selectivity. The small development table can correctly choose a sequential scan.

Existing vector metrics retain their names. Request/duration metrics add only the
low-cardinality boolean `filters_applied`, alongside status. DB spans contain filter
presence, number of active field predicates (tags count as one predicate), topK,
returned count and database duration. `ai.semantic.search` also captures embedding
duration separately in `ai.embedding.duration_ms`; the existing provider embedding
activity/metrics remain. Neither queries, vectors, metadata values nor tenant IDs are
added to spans or metric labels. Structured DB logs add only the numeric filter count.

## Postman

Index via POST `http://localhost:5000/api/semantic-search/documents` with JSON:

```json
{
  "id": "database-runbook",
  "title": "Database timeout runbook",
  "content": "Investigate the connection pool and PostgreSQL availability.",
  "metadata": {
    "department": "Engineering",
    "environment": "production",
    "category": "operations",
    "documentType": "runbook",
    "technology": "PostgreSQL",
    "severity": "high",
    "tags": ["database", "timeout"]
  }
}
```

Search via POST `http://localhost:5000/api/semantic-search/search`:

```json
{
  "query": "database connection timeout",
  "topK": 10,
  "minimumScore": 0.2,
  "filters": {
    "department": "Engineering",
    "environment": "production",
    "tags": ["database", "timeout"]
  }
}
```

Also verify: omitted filters, `{}` and explicit null fields; a single field; multiple
fields; tags with one missing value; no matches; score threshold combined with filters;
and HTTP 400 for unknown filter properties, blanks or tenantId. A result now includes
metadata alongside id/title/content/score. To switch lab tenants, change trusted
Lab:TenantId configuration and restart; do not place tenantId in a request. Verify
the tenant cannot read/count the other tenant's documents or overwrite its ID (409).
Live Postman calls use Bedrock; automated tests use deterministic fakes only.

## Verification

Use the existing solution test command. The optional PostgreSQL suite uses
VECTOR_DATABASE_TEST_CONNECTION and isolated GUID-named schemas, never application
rows. It covers containment, all-tags semantics, null serialization, empty metadata,
minimum score, tenant isolation, guarded upserts, schema constraints, setting isolation,
safe telemetry and migration/rollback. See the benchmark README for environment setup.
The in-memory implementation and legacy HTTP request shapes are also covered.
Grafana UI/live collector delivery and a production authenticated tenant resolver
were not verified/implemented by this section; no Bedrock calls occur during tests.
