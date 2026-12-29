# Section 3.7 — PostgreSQL full-text keyword search

The .NET 10 controller API adds **POST /api/search/keyword** alongside the unchanged
semantic endpoint **POST /api/semantic-search/search**, on port **5000**. Keyword
retrieval never calls Bedrock or an embedding model. Section 3.8 subsequently adds hybrid retrieval and Reciprocal Rank Fusion over
these services. Reranking and document chunking remain outside this section.

## Existing storage and project boundaries

This checkout stores retrieval units in **public.vector_documents**, with text in
**content**. It has no separate chunk table or parent-document/chunk relationship.
Each row is currently one document/retrieval unit. Keyword results therefore expose
both chunkId and documentId using that existing row's id; no synthetic chunking or
duplicate rows are introduced. Rank starts at one and is separate from lexicalScore.

AI.Core defines IKeywordSearchStore and keyword hit/request contracts, reusing
DocumentMetadata, MetadataFilter, MetadataJson and ITenantContext. Application owns
keyword request validation, configured limits, orchestration and ranked response
mapping. Infrastructure implements PostgreSQL retrieval using the **existing shared
NpgsqlDataSource** and scoped tenant context. API uses the shared SearchController introduced in Section 3.8.
The semantic provider, model routing, vector dimensions and existing endpoints remain.

## Migration and rollback

Apply existing initialization and migrations 003/004 first. From the repository root:

```powershell
Get-Content database/migrations/005-keyword-search.up.sql -Raw |
    docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
dotnet run --project src/EngineeringIntelligence.Api --launch-profile http
```

For another PostgreSQL deployment, use `psql -v ON_ERROR_STOP=1 -f <migration file>`
with your securely configured connection. Do not delete/recreate the database volume.
Migration 005 is manual, transactional and repeatable. It adds:

```sql
ALTER TABLE public.vector_documents
ADD COLUMN IF NOT EXISTS search_vector tsvector
GENERATED ALWAYS AS (to_tsvector('english'::regconfig, coalesce(content, ''))) STORED;

CREATE INDEX IF NOT EXISTS ix_vector_documents_search_vector
ON public.vector_documents USING gin (search_vector);
```

PostgreSQL computes vectors for existing rows and maintains them automatically when
content changes. No application backfill/model call is required. Embeddings, HNSW,
metadata, tenant ownership and documents are not changed by this migration. Adding
a stored column/index can rewrite/lock a populated table; schedule deployment work
appropriately. Rollback removes only the new GIN index and generated column:

```powershell
Get-Content database/migrations/005-keyword-search.down.sql -Raw |
    docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
```

The rollback/reapplication path is tested in an isolated schema. The local development
database remains on migration 005. Its six existing documents, content, embeddings
and metadata were checksum-verified unchanged, with vector/metadata indexes retained.

## TSVECTOR, GIN, query parsing and ranking

TSVECTOR contains normalized lexemes and their positions, not an embedding. English
processing removes common stop words and stems related forms, so `deploying` can
match `deploy`. The stored vector uses the explicit English configuration; queries
use **websearch_to_tsquery('english'::regconfig, @query)** to match it.

GIN is an inverted index from lexemes to matching rows. It helps select candidates;
the actual heap rows still undergo matching, metadata/tenant filtering and ranking.
Index existence alone is not proof that a given query used it. Small tables may
correctly use sequential scans. See the
[PostgreSQL tables/indexes documentation](https://www.postgresql.org/docs/16/textsearch-tables.html).

websearch_to_tsquery supports these web-style expressions:

| Query | Meaning |
|---|---|
| `payment` | Single keyword |
| `payment timeout` | payment AND timeout |
| `payment OR authentication` | Either term |
| `"connection timeout"` | Ordered phrase, respecting parsed positions |
| `payment -staging` | payment and not staging |
| `deploy` | English stemming |
| `the and of` | No searchable lexemes; HTTP 200 with empty results |

The `@@` operator matches a tsquery against the generated search_vector. All query,
tenant, limit and JSONB parameters are bound. There is no LIKE/ILIKE retrieval path.
SQL applies mandatory tenant and metadata predicates **before LIMIT**.

**ts_rank_cd** is PostgreSQL cover-density ranking, using lexical frequency and
proximity. This implementation uses its default weights/normalization. It is **not
BM25**: it does not implement BM25's corpus IDF/average-document-length calculation
or BM25 scoring formula. Scores are not cosine similarity or probabilities and need
not lie in [0,1]. Do not directly compare them to vector scores or across unrelated
queries. See [PostgreSQL query/ranking controls](https://www.postgresql.org/docs/16/textsearch-controls.html).
Rows are sorted by lexical_score DESC, then existing id using deterministic C
collation ASC; the application assigns one-based ranks without changing that order.

## Technical identifiers and metadata

Optional metadata now additionally accepts **service**, **team**, **source** and
**errorCodes**. Service/team reuse the existing scalar validation/filter semantics.
Source is an optional bounded text reference (up to 1000 characters), not fetched by
the server. MetadataFilter supports service, team and all-requested errorCodes in
addition to every Section 3.6 field. Empty/null fields remain unrestricted.

Ingestion extracts recognized codes from the same title/newline/content text it
already embeds; metadata itself is never embedded. Recognized forms are E-<2–16
letter/digit namespace, starting with a letter>-<3–6 digits> (for example E-PAY-042) and HTTP status identifiers (for example
HTTP 401). Codes are canonicalized uppercase, deduplicated and stored in errorCodes.
Explicit errorCodes must already be canonical, with at most 20 codes. Exception names
such as NullReferenceException remain searchable text; service names can be matched
exactly through metadata.service. This is deterministic extraction, not AI inference.

If the **entire trimmed query** is a recognized code, matchType is exact_identifier
and candidate selection uses structured JSONB errorCodes containment instead of
linguistic @@ matching. E-PAY-042 cannot select an E-PAY-043-only record. The returned
lexicalScore still comes from ts_rank_cd over content and may be zero for an identifier
supplied only in metadata; it is not an identifier-confidence or cosine score. With
other query text, matchType is full_text. This does not combine vector and keyword
retrieval or implement fusion.

Migration 005 deliberately does **not** rewrite existing metadata. Legacy documents
are immediately searchable linguistically, but exact-code mode requires structured
errorCodes. New ingestion populates these fields. Any explicit legacy metadata
enrichment/reingestion is a separate operator action; reingestion uses the existing
embedding pipeline and can incur charges. Nothing regenerates legacy embeddings on
startup or migration.

Tenant context remains server-controlled (Lab:TenantId in Development only). A body
tenantId, unknown filter field or access-override attempt is HTTP 400; SQL always ANDs
the trusted tenant predicate. Production still requires an authenticated ITenantContext
implementation; the lab context refuses to resolve outside Development. No new auth
or arbitrary tenant header is introduced.

## Configuration and API

```json
"KeywordSearch": {
  "DefaultTopK": 5,
  "MaxTopK": 100,
  "MaxQueryLength": 2000
}
```

Configuration is validated at startup: MaxTopK 1–100, DefaultTopK within that limit,
MaxQueryLength 1–10000 (default 2000). Queries must be nonblank. Bad query/limit/filter
values return existing trace-aware ProblemDetails conventions; malformed JSON and
unknown properties retain the existing controller binding-error behavior. No match
and stop-word-only queries return HTTP 200 with an empty results array.

POST `http://localhost:5000/api/search/keyword`, Content-Type application/json:

```json
{
  "query": "payment timeout",
  "topK": 5,
  "filters": {
    "service": "payment-service",
    "environment": "production"
  }
}
```

Response shape (scores/duration vary):

```json
{
  "query": "payment timeout",
  "searchType": "keyword",
  "matchType": "full_text",
  "resultCount": 1,
  "durationMs": 4.2,
  "results": [{
    "chunkId": "section37-payment-timeout-042",
    "documentId": "section37-payment-timeout-042",
    "title": "Payment gateway timeout E-PAY-042",
    "content": "...",
    "lexicalScore": 0.1,
    "rank": 1,
    "metadata": {"service":"payment-service","environment":"production","errorCodes":["E-PAY-042"]},
    "source": "kb://section-3.7/section37-payment-timeout-042"
  }]
}
```

For exact code lookup use `{"query":"E-PAY-042","topK":5}`. The same natural-language
query/filters may be sent to `http://localhost:5000/api/semantic-search/search` to
compare retrieval IDs/order. That existing semantic response retains its vector score.
Semantic calls require Bedrock and can incur charges; keyword calls do not. Do not
compare raw score magnitudes. No hybrid/RRF/reranking endpoint is added.

## Development dataset and Postman

`database/seeds/section-3.7-documents.json` contains 20 synthetic engineering records
covering payments/E-PAY-042/E-PAY-043, authentication HTTP 401/403, NullReferenceException,
database connection timeouts, Kafka lag, ECS deployments, DynamoDB throttling, rate
limiting and password resets. Service/environment/team/documentType/source vary.

Start the Development API and manually execute:

```powershell
powershell -File scripts/Seed-Section37.ps1
```

The script permits only loopback URLs and verifies the Development-only OpenAPI route.
It uses the **existing ingestion endpoint** to generate real embeddings and guarded
upserts, so the same rows support both search types. Stable section37-* IDs prevent
duplicates. A keyword preflight finds existing tagged seed IDs and skips them on
repeat runs; `-Force` explicitly reingests/updates them. It never deletes documents.
Use the configured lab tenant-a: globally unique IDs owned by another tenant correctly
cause 409 rather than an overwrite. Initial/forced ingestion invokes Bedrock and incurs
normal usage; the script is never executed automatically. Set MaxTopK=100 (default)
for its preflight. Automated tests seed through this same ingestion service/API with
fake embeddings against an isolated real PostgreSQL schema, never AWS.

Import `postman/Section-3.7.postman_collection.json` and its accompanying environment.
baseUrl defaults to http://localhost:5000. Current lab HTTP endpoints have no auth;
the collection uses noauth and cannot override the server tenant. Apply any existing
deployment auth externally if your authenticated tenant integration adds it. Keyword
examples include syntax, exact codes, filters, stop words, no matches and validation
errors with assertions. The separate **semantic comparisons folder calls Bedrock**;
do not run it unintentionally when checking that keyword retrieval is free of model
calls. Postman execution is manual; the API and SQL behavior is covered by automated
tests without an in-memory full-text substitute.

## pgAdmin and ready-to-run SQL

Connect to ai_engineering as ai_user in the existing local pgAdmin. When pgAdmin runs
in Compose, use host vector-db and container port 5432; from the host machine use
localhost:5433. Use your local configured credentials, not committed passwords.
Inspect public.vector_documents columns/indexes and the stored search_vector.

```sql
SELECT column_name, data_type, is_generated, generation_expression
FROM information_schema.columns
WHERE table_schema='public' AND table_name='vector_documents';

SELECT indexname, indexdef FROM pg_indexes
WHERE schemaname='public' AND tablename='vector_documents';

SELECT id, search_vector, metadata->'errorCodes' AS error_codes
FROM public.vector_documents WHERE tenant_id='tenant-a' ORDER BY id LIMIT 20;

SELECT websearch_to_tsquery('english'::regconfig, 'payment timeout');
SELECT websearch_to_tsquery('english'::regconfig, 'payment OR authentication');
SELECT websearch_to_tsquery('english'::regconfig, '"connection timeout"');
```

An equivalent linguistic query and plan inspection (no model call):

```sql
EXPLAIN (ANALYZE, BUFFERS)
WITH q AS (SELECT websearch_to_tsquery('english'::regconfig, 'payment timeout') AS value)
SELECT id, ts_rank_cd(search_vector, q.value) AS lexical_score
FROM public.vector_documents CROSS JOIN q
WHERE tenant_id='tenant-a'
  AND metadata @> '{"service":"payment-service","environment":"production"}'::jsonb
  AND search_vector @@ q.value
ORDER BY lexical_score DESC, id COLLATE "C" ASC LIMIT 5;
```

Look for a Bitmap Index Scan on ix_vector_documents_search_vector followed by heap
matching/filtering/ranking. A sequential scan on a tiny table is valid. To inspect
eligibility only, run EXPLAIN inside BEGIN / SET LOCAL enable_seqscan=off / ROLLBACK;
a forced plan is not a natural performance result. Do not remove tenant predicates
when comparing plans or querying data. Standalone DBA SQL is privileged and does not
replace the API's trusted tenant boundary.

Exact identifier candidate lookup is independently expressible as:

```sql
SELECT id, metadata FROM public.vector_documents
WHERE tenant_id='tenant-a'
  AND metadata @> '{"errorCodes":["E-PAY-042"]}'::jsonb
ORDER BY id COLLATE "C" ASC LIMIT 5;
```

## Logs, metrics, traces and tests

The existing EngineeringIntelligence.AI meter/source and OTLP endpoint localhost:4318
are reused. Spans: ai.keyword.search, ai.keyword.retrieve.postgresql and
ai.keyword.results.process. They record keyword search type, mode, topK, filter count,
result count and normal span durations. Logs include only bounded operational fields,
counts/duration and safe exception types, never raw queries, content or filter values.

Metrics: ai.keyword.search.requests, ai.keyword.search.duration (seconds),
ai.keyword.search.zero_results and ai.keyword.search.failures. Request/duration labels
are only fixed status/match_type values; no IDs, query strings or metadata labels.
Validation and caller cancellation have distinct statuses and are not counted as
backend failures. Existing correlation headers/log scopes remain.

In Grafana Explore, discover `{__name__=~".*ai_keyword_search.*"}` in Prometheus,
find the named spans in Tempo and correlate completion/failure logs in Loki. Typical
Prometheus names include ai_keyword_search_requests_total and
ai_keyword_search_duration_seconds_bucket; inspect your collector's actual naming.

```powershell
dotnet build EngineeringIntelligence.slnx --configuration Release
dotnet test EngineeringIntelligence.slnx --configuration Release
```

Set VECTOR_DATABASE_TEST_CONNECTION securely to opt into the existing PostgreSQL
fixture; otherwise database tests report explicit skips. Tests create/drop only their
GUID-named schemas. They cover single/multi-word AND/OR, phrases, exclusion, stemming,
stop words/no matches, metadata before LIMIT, exact identifiers versus neighboring
codes, deterministic ties/ranks, cancellation while blocked on a real database lock,
tenant isolation, generated-column updates and migration rollback. A real-DB HTTP
test seeds all 20 documents through existing ingestion with fake embeddings, proves
keyword requests do not increment embedding/model calls, then performs the equivalent
semantic request and observes its embedding call. Unit/HTTP tests cover malformed,
blank/oversized queries, invalid limits/filters, configured defaults, telemetry and
dataset uniqueness. No default test invokes AWS.

The live Bedrock seeder/semantic quality comparison, Postman UI execution and live
Grafana delivery are manual verification steps; automated tests use deterministic
embeddings so they do not establish semantic retrieval quality.

## Files in this section

Created: migration 005 up/down; AI.Core/Embeddings/DocumentIdentifiers.cs;
AI.Core/KeywordSearch/IKeywordRetriever.cs; Application/KeywordSearch request/response,
options, service and telemetry files; Infrastructure/KeywordSearch/PostgresKeywordRetriever.cs;
API/Controllers/SearchController.cs; the 20-document JSON dataset, development
seed script, Postman collection/environment, keyword unit/options/HTTP/PostgreSQL tests
and this guide.

Modified: existing metadata/filter/serialization contracts and validation; semantic
ingestion enrichment; Application and Infrastructure DI; API error translation and
appsettings; route/OpenAPI inventory tests; the existing PostgreSQL fixture (shared
through a partial test class); migration guide and root README. No project/package
reference or Bedrock implementation changes were needed.
