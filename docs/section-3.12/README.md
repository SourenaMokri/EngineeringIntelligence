# Section 3.12: Semantic response caching

The existing controller API remains on **http://localhost:5000**. Redis exact
caching and PostgreSQL semantic caching apply only to the dedicated ask endpoint.
Existing chat, streaming, conversation, tool and retrieval behavior is preserved.

## Architecture and changed files

- `Application/SemanticCaching`: contracts, validated options, eligibility,
  SHA-256 keys, match validation, orchestration, coalescing, metrics and evaluation.
- `Infrastructure/SemanticCaching`: Redis adapter, Npgsql repository, a dedicated
  EF Core context/entity/migration, trusted identity, context/dataset resolution
  and cleanup worker. Existing retrieval tables retain their SQL migration workflow.
- `Api/Controllers/SemanticCacheController.cs`: six controller actions with DTO
  validation and pagination. All are Development-only because authentication and
  authenticated user/permission contexts do not exist in this solution yet.
- `Application/Prompts/EngineeringKnowledge/v1/system.txt`: versioned knowledge
  prompt loaded through the existing file provider and included in publish output.
- Existing DI, physical-attempt accounting, Titan usage observation, pricing and
  OTLP fallback configuration are extended. Input-only embedding pricing permits
  zero output cost. EF runtime/tooling and Microsoft.Extensions use compatible
  .NET 10 patches; AWS SDK, Npgsql and existing resilience/budget handling remain.
- Compose, the API Dockerfile, Postman collection, 60-pair evaluation dataset,
  Grafana dashboard/provider, provisioning script and automated tests are included.

The request resolves model, prompt and active embedding profile once, checks
eligibility and the persisted owner generation, then checks Redis. On an exact
miss it coordinates identical requests within this process, rechecks, embeds once,
searches compatible candidates and applies threshold/lexical validation. A semantic
hit is promoted under the incoming question's exact Redis key. A miss invokes the
existing IModelInvoker with no tools or fallback-model opt-in, then reuses the query
vector when persisting the answer. Incomplete responses, refusals and failures are
not cached. Cache writes cannot discard a successful generation.

Scope hashes include trusted tenant/user/permission identity, the entire embedding
profile, model, prompt version/content hash, generation settings, language, use case,
namespace/version and persisted generation. Threshold, length limits and a policy
revision also participate in scope hashing. Exact question hashes preserve case,
punctuation and whitespace. Identity and eligibility flags cannot be supplied by
HTTP clients. Only standalone English general software engineering questions are
approved. Personal, sensitive, dynamic, history/tool/attachment-related and
unsupported questions bypass caching. Detection and semantic validation are
conservative heuristics, not semantic proofs or a complete sensitive-data detector.

## Migrations and startup

Retain existing database volumes. Section 3.11 must already have a verified active
embedding version, normally v1. Follow its legacy provenance checks before running
migration 010; vector length alone cannot establish the legacy embedding model.

```powershell
docker compose up -d vector-db redis
Get-Content database/migrations/011-semantic-response-cache.up.sql -Raw |
  docker exec -i ai-vector-db psql -U ai_user -d ai_engineering -v ON_ERROR_STOP=1
if ($LASTEXITCODE -ne 0) { throw 'Cache migration failed.' }
```

Alternatively use the actual EF migration with a connection string obtained from
your local secret source, without printing or committing credentials:

```powershell
dotnet tool install dotnet-ef --version 10.0.12 --tool-path artifacts/tools
# Set ConnectionStrings__VectorDatabase from your secret source.
artifacts/tools/dotnet-ef database update --project src/EngineeringIntelligence.Infrastructure --context SemanticCacheDbContext
```

Use either approach; both maintain the same `__EFMigrationsHistory` entry.
There is no migration at API startup. This migration creates only
semantic_cache_entries and semantic_cache_generations and generates no embeddings.
The EF Down migration drops only cache tables. Stop cache traffic and bump
CacheVersion before recreating/restoring a cache database: retained Redis data
must not become reachable after a persisted generation reset.

For the API locally, Redis defaults to localhost:6379 and PostgreSQL to localhost:5433.
Keep your existing database/AWS credentials configured through their normal sources:

```powershell
$env:SemanticCache__Enabled = 'true'
$env:Lab__TenantId = 'semantic-cache-local-lab'
dotnet run --project src/EngineeringIntelligence.Api --launch-profile http
```

For the **same API** in Docker:

```powershell
docker compose --profile api up -d --build api
```

The optional api profile uses redis:6379 and vector-db:5432, binds localhost:5000,
passes PostgreSQL's password through PGPASSWORD and exports to the existing host
collector. Supply AWS credentials through the environment variables in Compose or
your normal workload identity. `.env` and credentials are excluded from the image.
The lab profile intentionally uses Development. No production deployment or
authentication is added. Startup does not call Bedrock or run evaluations.

## Configuration

SemanticCache options validate at startup. Override with the existing
`SemanticCache__Setting` environment convention.

| Setting | Default |
|---|---|
| Enabled | false |
| ExactCacheEnabled / SemanticCacheEnabled | true / true |
| SimilarityThreshold | 0.95 |
| ExactCacheTtlMinutes / SemanticCacheTtlMinutes | 30 / 1440 |
| MaxQuestionLength / MaxResponseLength | 2000 / 20000 |
| CandidateCount | 5 |
| CacheNamespace / CacheVersion | engineering / v1 |
| InfrastructureTimeoutMilliseconds | 1500 |
| CleanupIntervalSeconds / CleanupBatchSize | 300 / 500 |
| EvaluationTimeoutSeconds | 300 |
| RedisConnection | localhost:6379 |
| DevelopmentUserId / PermissionVersion | semantic-cache-lab-user / lab-v1 |

The isolated Development identity combines configured Lab:TenantId,
DevelopmentUserId and PermissionVersion. Replace ICacheIdentityContext and route
authorization before exposing this beyond Development. If the active Section 3.11
profile cannot be resolved, ask bypasses caches and attempts normal generation.
The existing AiCostManagement model list includes a configurable Titan V2 input
estimate of USD 0.02/million tokens with zero output cost. Review your applicable
region/contract pricing before live use; these are estimates, not billing data.

## Isolation, invalidation and availability

Redis uses System.Text.Json and a TTL capped by the exact TTL and original entry's
remaining database lifetime. Promotion never renews the original semantic lifetime.
Nullable vectors let exact-only mode retain durable invalidation without embedding.

Parameterized queries materialize compatible scope/generation/version/dimension/
expiry rows before calculating cosine distances. Incompatible vectors cannot reach
the distance operator. Unique scope/question-hash, scope/version/dimension/expiry,
owner/generation and expiry indexes support this bounded cache workload. Ranking
is exact within the filtered scope to avoid ANN recall loss at the reuse threshold;
no incompatible global fixed-dimension vector index is introduced.

ON CONFLICT writes use the same owner-generation lock as invalidation. Invalidation
advances the persisted generation and deletes authorized rows atomically, fencing
old in-flight writes. Deleting one entry conservatively invalidates **all entries
and Redis aliases for that tenant/user/namespace**. Clear invalidates that owner.
Other identities remain separate. Old Redis keys become unreachable, then expire;
neither KEYS nor SCAN is used. Cleanup removes expired/old-generation rows in bounded
SKIP LOCKED batches. Changing model/prompt/permissions/profile/cache version also
changes the scope hash automatically.

The generation read is required even for Redis hits. PostgreSQL unavailability
bypasses caching so stale aliases cannot evade invalidation. Redis failures degrade
to semantic search/generation. Cache operations use bounded timeouts; cancellation
propagates. Coalescing is per process, not a distributed lock. A cancelled leader
ends its wave; remaining callers can retry. Logs and metric tags exclude prompts,
answers, vectors, credentials and identities.

## API and Postman

Import `postman/Section-3.12.postman_collection.json`, using baseUrl port 5000.
All management/evaluation operations are Development-only and owner-scoped.

| Method | Route | Behavior |
|---|---|---|
| POST | /api/semantic-cache/ask | `{"question":"What is HTTP caching?"}` |
| GET | /api/semantic-cache/stats | Live owner entries, hits and stored generation cost |
| GET | /api/semantic-cache/entries?page=1&pageSize=20 | Metadata/answers without vectors; pageSize 1-100 |
| DELETE | /api/semantic-cache/entries/{id} | Delete/invalidate; foreign IDs return 404 |
| DELETE | /api/semantic-cache/entries | Clear/invalidate this owner |
| POST | /api/semantic-cache/evaluate | Manual paid evaluation; no request body |

Responses contain cacheStatus (Miss/ExactHit/SemanticHit/Coalesced/Bypass), similarity,
entry ID, lookup/total durations and generation/embedding call flags. Usage contains
**current-request** generation/embedding tokens, known estimated inference and
embedding costs, and avoided generation cost. Exact hits have zero inference cost;
semantic hits include embedding cost without replaying original generation tokens.
Coalesced followers have no inference charge. Observed physical attempts are
included; unknown attempts set isComplete=false and unknownInferenceAttempts, so
known cost is a lower bound. Stored generation cost estimates a successful call,
not earlier failures/retries.

Run the collection after migrations/enabling. It covers miss/exact repeat,
paraphrase/promotion, number/opposite-operation vetoes, personal/dynamic bypass,
rejected identity flags, pagination and invalidation. A paraphrase may remain a
miss at 0.95; that safe outcome is accepted. Set allowPaidEvaluation=true only for
an intentional live evaluation. Stop the relevant local dependency temporarily to
check graceful failure; a successful Bedrock answer must still be returned.

## Evaluation

`Api/EvaluationData/semantic-cache-evaluation.json` contains 60 labelled pairs:
20 paraphrases and 40 negatives covering unrelated/related concepts, negations,
HTTP codes, framework/software versions, numbers, opposing operations and
environments. Each distinct question is embedded once and reused across
0.80, 0.85, 0.90, 0.92, 0.95, 0.97 and 0.99. Reports include TP/TN/FP/FN, precision,
recall and F1 for similarity alone and with validation. Evaluation neither reads
nor populates response caches and never generates answers. Fake-provider tests do
not establish live accuracy or calibrate 0.95.

## Observability

The existing EngineeringIntelligence.AI meter/activity source exports cache
instruments. Spans cover Redis, embedding, vector search, validation, generation,
writes, invalidation and cleanup. Verified Prometheus names:

```text
ai_cache_requests_total
ai_cache_lookup_duration_milliseconds_bucket
ai_cache_similarity_bucket
ai_cache_errors_total
ai_cache_rejected_total
ai_cache_avoided_cost_total
ai_cache_embedding_cost_total
ai_cache_entries
ai_cache_cleanup_total
```

There was no checked-in Grafana provisioning. The new provider follows the inspected
LGTM container's file-provider structure and existing prometheus datasource UID:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Provision-SemanticCacheDashboard.ps1
```

The script stores the JSON under /data/grafana/dashboards, copies a provider beside
existing providers and immediately imports it using the local stack's configured
anonymous Admin API. The file provider loads at the next Grafana provisioning
reload/restart. If anonymous administration is disabled, import the same JSON in
an authenticated Grafana session. Other dashboards/volumes are preserved.

Open **AI Semantic Cache Performance** at
http://localhost:3000/d/ai-semantic-cache/ai-semantic-cache-performance.
Entry count is a cleanup-cycle snapshot. Synthetic export checks use status
Verification and do not represent real Bedrock traffic. The programmatic OTLP
fallback includes HTTP/protobuf signal paths; explicit environment settings retain
precedence.

## Verification

```powershell
dotnet build EngineeringIntelligence.slnx --configuration Release
dotnet test EngineeringIntelligence.slnx --configuration Release
# Set VECTOR_DATABASE_TEST_CONNECTION from your secret source.
$env:REDIS_CACHE_TEST_CONNECTION = '127.0.0.1:6379'
$env:RUN_CACHE_TELEMETRY_TESTS = '1'
dotnet test EngineeringIntelligence.slnx --configuration Release
```

PostgreSQL tests create isolated GUID-named schemas. Redis tests use isolated
keys/identities. Bedrock is mocked by default, including the complete HTTP workflow
against real Redis/PostgreSQL. The earlier live retrieval test remains separately
opt-in. Live Bedrock cache/evaluation calls and Postman UI execution remain manual.

Verified during implementation: Release build with zero warnings/errors; 404 unit
tests and 222 integration tests passed, including the full dataset evaluation with
fake embeddings, real Redis/PostgreSQL HTTP caching, isolated-schema migrations and
synthetic OTLP delivery. The existing opt-in live Bedrock retrieval test was skipped.
Changed C# files passed formatting verification. Compose configuration, API image
build and container health/OpenAPI smoke checks passed. The dashboard was imported
into the running Grafana instance and its metric names verified in Prometheus.
