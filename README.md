# Engineering Intelligence Platform

## Module 3.12: Semantic response caching

The dedicated Development controller endpoint adds Redis exact caching,
version-compatible PostgreSQL semantic caching, durable scope invalidation,
request coalescing, usage metadata and threshold evaluation. See the
[Section 3.12 guide](docs/section-3.12/README.md) for migrations, Docker/local
configuration, Postman scenarios and the AI Semantic Cache Performance dashboard.
Caching is disabled by default; existing endpoints retain their behavior.

## Module 3.11: Embedding versioning and re-indexing

Durable incremental re-indexing, revision-aware activation/rollback, and embedding
version comparisons extend the existing retrieval services. See the
[Section 3.11 guide](docs/section-3.11/README.md) for migrations, configuration and
Postman verification. Versioning stays disabled until explicitly configured;
no paid full Bedrock re-index runs automatically.

A .NET 10 modular monolith for Applied AI Engineering Module 2, Sections 2.1–2.14, and Module 3 embeddings and semantic search. The ASP.NET Core controller-based API remains the only deployable application and runs on port **5000**. Amazon Nova Micro, the existing AWS credential chain, in-memory conversation/job storage and the external Docker observability stack are retained. Vector documents use PostgreSQL with pgvector.

## Module 3.8: Hybrid search and Reciprocal Rank Fusion

`POST http://localhost:5000/api/search/hybrid` runs the existing semantic and keyword
services concurrently and combines their ranked candidates using weighted RRF.
Existing endpoints remain unchanged. Public topK defaults to 5 (maximum 20); internal
candidate retrieval supports up to 100 independently of public semantic/keyword limits.
Both branches apply the same trusted tenant and metadata restrictions before ranking.
Each database operation leases an independent connection from the existing data source.

HybridSearch configuration defaults to RrfK=60, CandidateMultiplier=4,
MaxCandidates=100, SemanticWeight=1, KeywordWeight=1, EnablePartialResults=true and
BranchTimeoutSeconds=10. Options are validated at startup. Expected infrastructure
failures can produce partial results; two failed branches, or one when partial results
are disabled, return 503 ProblemDetails. Caller cancellation, validation, access denial
and unexpected errors propagate through existing error handling.

Optional diagnostics retain original retrieval scores, ranks, RRF contributions,
candidate counts and durations. Existing OpenTelemetry exports the four search.hybrid
spans and ai.hybrid.search metrics without query/content/embedding values. No schema
migration or new package is required. Live hybrid calls use the existing Bedrock model.
See the [Section 3.8 guide](docs/section-3.8/README.md) and import the
[Postman collection](postman/Section-3.8.postman_collection.json) for examples,
configuration, failure scenarios and verification details.

## Module 3.7: PostgreSQL full-text keyword search

`POST http://localhost:5000/api/search/keyword` adds English PostgreSQL full-text
retrieval beside the existing semantic search. It uses a stored generated
`vector_documents.search_vector` and GIN index, websearch_to_tsquery, @@ and ts_rank_cd,
with relevance descending and deterministic ID ordering. ts_rank_cd is cover-density
ranking, **not BM25 or cosine similarity**. No Bedrock/embedding model is called by
keyword retrieval. Query/limit validation, tenant isolation, metadata filtering,
cancellation, rate limiting and existing OpenTelemetry remain in place.

There is no separate chunk table in this checkout; each vector_documents row is one
retrieval unit, so chunkId and documentId both use its existing id. New optional
metadata fields service/team/source/errorCodes support engineering identifiers and
source references. Ingestion deterministically extracts recognized error codes;
whole-code queries select exact structured identifiers separately from linguistic
matching. Existing metadata is not rewritten by the migration. Semantic ingestion
still embeds only title/newline/content. Section 3.8 adds hybrid search and RRF over
these existing services; the existing reranking implementation is also reused by RAG.

Apply `database/migrations/005-keyword-search.up.sql` after 003/004, restart the API,
and optionally run `powershell -File scripts/Seed-Section37.ps1` to seed 20 development
documents through the existing ingestion endpoint. **Initial/forced live seeding
and semantic comparisons call Bedrock; keyword requests do not.** Repeat seeding skips
existing seed IDs unless -Force is specified. Existing documents become linguistically
searchable automatically when migration 005 populates the generated column.

See the [Section 4.2 guide](docs/section-4.2/README.md) for RAG requests, active-version
storage, SQL inspection and the existing idempotent reindex/backfill endpoint.
Development enables embedding versioning; its lifecycle schema and an active profile
must already exist. Orion's NULL legacy vector columns do not indicate missing
active-version embeddings. Use reindexing for existing documents; the guide separately
describes `scripts/Seed-Section42.ps1` for ingesting genuinely new seed documents.

Import the Section-3.7 Postman collection/environment under `postman/` for keyword
syntax, identifiers, filters, validation and equivalent semantic examples. See the
[Section 3.7 README](docs/section-3.7/README.md) for configuration, migration/rollback,
response contracts, pgAdmin SQL, EXPLAIN ANALYZE, exact identifier behavior, metrics,
traces and testing instructions.

## Module 3.6: Metadata filtering and tenant-scoped search

Document ingestion optionally accepts `metadata`; semantic search optionally accepts
`filters`. Separate provider-neutral DocumentMetadata/MetadataFilter contracts support
department, environment, category, documentType, technology, severity and tags. Search
results add metadata while older request bodies remain valid. Null fields and empty
tag lists are unrestricted; multiple fields use AND and every requested tag must be
present. Values are exact/case-sensitive, nonblank and limited to 100 characters,
with at most 20 tags. Unsupported properties, malformed values and body tenantId
fields return 400 before a model call. Filters are never embedded.

Migration `004-vector-document-metadata.up.sql` adds tenant_id and JSONB metadata,
backfills development rows to tenant-a, removes the temporary tenant default and
adds the JSON-object constraint plus tenant B-tree/metadata GIN indexes. Existing
documents, embedding values and HNSW indexes remain. The current database's pgvector
1.0.0 supports the required iterative scans (minimum supported version 0.8.0).

`DevelopmentTenantContext` reads `Lab:TenantId=tenant-a` from Development configuration.
It refuses to resolve a lab tenant outside Development. Production requires a trusted
authenticated ITenantContext implementation; there is no body/header tenant override
or development fallback. Vector stores resolve this context on every operation.
Searches/counts are tenant-scoped and upserts cannot overwrite another tenant's globally
unique ID (409). No delete operation is introduced. PostgresVectorStore/ITenantContext
are scoped; the shared NpgsqlDataSource remains singleton.

VectorSearch adds `HnswIterativeScan="strict_order"`; allowed modes are strict_order
and off. Both iterative_scan and ef_search are transaction-local and tested against
pool reuse after commit/rollback. Existing vector metrics keep their names and add
only a boolean filters_applied label to request/duration series. DB spans/logs record
numeric filter count/topK/result count/duration; `ai.semantic.search` spans record
embedding generation duration separately. No metadata values or tenant IDs are
added to telemetry. The query remains parameterized cosine-distance ordering with
tenant and JSONB containment predicates.

See [database/migrations/README.md](database/migrations/README.md) for migration order,
guarded rollback, configuration, Postman bodies, contract semantics and verification.
The local migration was applied and all six documents/embedding values and HNSW index
were verified unchanged. Restart the API after deploying the code/migration.

## Module 3.5: HNSW indexing and vector search performance

Infrastructure now performs each vector database search on one pooled connection and
transaction. It applies `set_config('hnsw.ef_search', @efSearch, true)` with
`efSearch = max(HnswEfSearch, topK)`, orders by cosine distance ascending and closes
the reader before commit. Transaction-local configuration cannot leak into the next
pooled request. Optional minimum similarity filtering and all request/response shapes
are retained; equal-score tie order is unspecified for approximate search.

```json
"VectorSearch": {
  "HnswEfSearch": 40,
  "MaxTopK": 50
}
```

Both settings are startup-validated in the range 1–1000, keeping the effective value
within the supported ef_search configuration range. The default HTTP top-K limit is
now **50**, checked before embedding generation; set `VectorSearch:MaxTopK` to 100 to
retain the prior limit. Environment overrides use `VectorSearch__HnswEfSearch` and
`VectorSearch__MaxTopK`. Routes, JSON names, optional score filtering and cancellation
remain unchanged. With approximate indexing, filtering may return fewer than topK
rows, and recall depends on the data and ef_search.

The manual migration, rollback, complete benchmark sequence, EXPLAIN guidance,
executed local results and opt-in database test instructions are in
[database/benchmarks/README.md](database/benchmarks/README.md). The migration adds the
HNSW cosine index with m=16 and ef_construction=64; it does not change documents or
regenerate embeddings. Benchmarks are never run on startup. Application/AI.Core
interfaces and the shared Npgsql data source remain unchanged.

The dedicated `ai.vector.search` activity and these instruments reuse the existing
`EngineeringIntelligence.AI` activity source/meter and OTLP exporter at localhost:4318:

| Instrument | Kind | Meaning |
|---|---|---|
| `ai.vector.search.duration` | Histogram, seconds | Database search, including connection checkout and transaction; excludes Bedrock generation |
| `ai.vector.search.requests` | Counter | Completed search attempts, tagged only by success/error/cancelled status |
| `ai.vector.search.results` | Histogram | Returned row count for successful searches, including zero |
| `ai.vector.search.errors` | Counter | Failed database searches; caller cancellation is excluded |
| `ai.vector.search.top_score` | Histogram | First result's similarity; omitted for empty results |

Logs include topK, effective ef_search, row count, duration and safe exception type.
No vector, raw query, document content or credential is logged. Request trace/correlation
middleware is retained. Numeric topK/ef_search values are span fields, not metric labels.
The database span does not claim which index PostgreSQL used; verify that with EXPLAIN.

In Grafana Explore, select the existing Prometheus source and discover metric names
with `{__name__=~".*ai_vector_search.*"}` after issuing a search. Standard OTLP-to-
Prometheus naming typically yields `ai_vector_search_requests_total`,
`ai_vector_search_errors_total`, `ai_vector_search_duration_seconds_bucket` and the
histogram `_sum`/`_count` series for results and top_score. Confirm the actual names in
your collector setup. Useful example queries are:

```promql
sum(rate(ai_vector_search_requests_total[5m]))
sum(rate(ai_vector_search_errors_total[5m]))
histogram_quantile(0.95, sum by (le) (rate(ai_vector_search_duration_seconds_bucket[5m])))
sum(rate(ai_vector_search_results_sum[5m])) / sum(rate(ai_vector_search_results_count[5m]))
```

Use Tempo to find `ai.vector.search` spans within semantic-search request traces and
Loki to inspect the correlated structured completion/failure logs. Collector absence
does not block a local search; PostgreSQL availability is required.

For Postman, POST `http://localhost:5000/api/semantic-search/search`, Content-Type
`application/json`, body `{"query":"database connection timeout","topK":10,"minimumScore":0.2}`.
Check the existing query/totalDocuments/resultCount/results contract, descending
scores and score threshold. An omitted minimumScore remains valid; omitted topK
defaults to 3. topK=0 or 51 returns HTTP 400 at default configuration before Bedrock
is called. Live HTTP requests generate embeddings and incur normal Bedrock usage;
automated tests use fake providers. HTTP latency includes Bedrock, while the new
database duration metric does not.

## Module 3.1: Amazon Titan Text Embeddings V2

**Endpoint:** `POST http://localhost:5000/v1/embeddings`

In Postman, select POST, set `Content-Type: application/json`, choose Body > raw > JSON, and send:

```json
{
  "text": "Database connection timeout"
}
```

The response contains `modelId`, `dimensions`, `inputTokens`, `durationMs` and the complete generated `embedding` float array. It is not a placeholder or a cached vector. Configure AWS credentials/model access normally before manually invoking this endpoint; live requests incur normal Bedrock charges. Automated tests use fake clients only.

The Bedrock section adds these settings while preserving the existing chat model, region, routing/fallback settings and other configuration:

```json
{
  "Bedrock": {
    "Region": "ap-southeast-2",
    "ChatModel": "apac.amazon.nova-micro-v1:0",
    "EmbeddingModel": "amazon.titan-embed-text-v2:0",
    "EmbeddingDimensions": 1024,
    "NormalizeEmbeddings": true
  }
}
```

Dimensions must be **256, 512 or 1024**, and an embedding model must be populated; the existing Options `ValidateOnStart` pattern validates both. Environment overrides such as `Bedrock__EmbeddingDimensions` work normally.

`IEmbeddingService` and `EmbeddingResult` live in AI.Core. The scoped `TitanEmbeddingService` and internal `TitanEmbeddingResponse` live in AI.Bedrock. They reuse the singleton `IAmazonBedrockRuntime`, invoke **InvokeModelAsync** with `inputText`, `dimensions` and `normalize`, and dispose request/response streams. The existing generic resilience implementation provides bounded retries, timeout handling and a separate singleton embedding circuit, so chat's circuit and fallback selection remain unaffected. Each retry recreates its consumed request stream. Provider attempts share the existing concurrency limiter; HTTP requests use the existing `ai-api` rate-limit policy. There is no embedding fallback to a chat model.

Input must be nonblank and at most **50,000 characters**. Output must be nonempty, match configured dimensions and contain only finite values. When normalization is enabled, magnitude is computed using double-precision accumulation and must be within **0.001 of 1**; disabling normalization skips only that magnitude check. Invalid provider JSON/vectors become provider-neutral `InvalidResponse` errors and the existing handler returns 502 ProblemDetails. AWS errors, rate/capacity limits, timeouts and cancellation retain existing classification conventions.

The logical span is **`ai.embedding.generate`**, emitted through `AiOperationObserver`. It includes model ID (`gen_ai.request.model`), dimensions (`ai.embedding.dimensions`), known input tokens (`gen_ai.usage.input_tokens`), duration (`ai.embedding.duration_ms`), success (`ai.embedding.success`) and operation status (`ai.status`). Physical attempts reuse existing model metrics and spans. Known embedding input tokens are emitted once to the existing token meter; raw input text and embedding values are never logged or attached to traces. Titan pricing and budget reservations are not invented or added to the chat-only usage ledger; embedding cost/budget accounting is outside this section.

Embedding comparison is available at `POST http://localhost:5000/api/embeddings/compare`, with `/v1/embeddings/compare` retained as an alias. Send `{"text1":"Database connection timeout","text2":"Unable to connect to the database"}`. Both fields are required and limited to 5,000 characters. The response contains `cosineSimilarity`, `cosineDistance` and `dimensions`. `EmbeddingComparisonService` generates two embeddings concurrently using the existing provider pipeline, propagates cancellation and calculates cosine similarity using the provider-neutral `VectorSimilarity` component. Distance is `1 - similarity`. Each comparison performs two embedding operations; no workflow-level retries are added. Generation is also available at `/api/embeddings`, while `/v1/embeddings` remains supported.

`IVectorStore`, `VectorDocument` and `SemanticSearchResult` are provider-neutral contracts in AI.Core. Infrastructure registers a scoped `PostgresVectorStore` and singleton vector-enabled `NpgsqlDataSource`. Parameterized SQL provides tenant-scoped upsert/count/search, cosine ranking using `<=>`, metadata containment, optional minimum score and top-K selection; equal-score ordering is unspecified. Upserts preserve created_at/ownership and refresh updated_at. The schema uses VECTOR(1024), matching the default embedding dimensions; changing embedding dimensions requires a matching schema/data migration. `InMemoryVectorStore` remains available for isolated tests with equivalent tenant/filter semantics. Application registers `ISemanticSearchService` / `SemanticSearchService` as scoped; indexing embeds title and content separated by a newline, and searching embeds only the query. Cancellation flows through embedding and storage operations.

`ConnectionStrings:VectorDatabase` configures PostgreSQL at localhost:5433, database ai_engineering, user ai_user, pooling enabled and maximum pool size 50. Supply a password-bearing connection string through API user secrets or the `ConnectionStrings__VectorDatabase` environment override; do not commit credentials. The ignored root `.env` supplies `VECTOR_DB_PASSWORD` and `PGADMIN_PASSWORD` to Docker Compose only and is not automatically loaded by ASP.NET Core. Configure both locally; Compose contains only environment references. `database/init` enables pgvector and creates vector_documents on first initialization of an empty PostgreSQL data volume; apply migrations 003 and 004 afterward. Existing volumes require explicitly applying migrations; do not delete a populated volume. The Compose file retains database data in its named volume. No live database verification is implied by the default automated tests.

Index a document with `POST http://localhost:5000/api/semantic-search/documents` and JSON `{"id":"db-timeout","title":"Database issue","content":"Database connection timeout"}`. ID, title and content are required. Reusing an ID replaces its document. Search with `POST http://localhost:5000/api/semantic-search/search` and JSON `{"query":"connection failure","topK":3,"minimumScore":0.5}`. Query is required; topK defaults to 3 and must be 1–VectorSearch:MaxTopK (50 by default); minimumScore is optional and must be -1–1. The response includes query, totalDocuments, resultCount and results containing id, title, content and score. Both endpoints reuse the existing HTTP rate-limit policy and global provider error handling.

## Operational probes, correlation and validation

- `GET /health` retains the existing JSON `{ "status": "Healthy" }` contract.
- `GET /health/live` executes no dependency checks and returns plain-text `Healthy` when the application can respond.
- `GET /health/ready` runs the `ready`-tagged `bedrock-configuration` check. It returns 200/`Healthy` when Region and ChatModel are populated, or 503/`Unhealthy` when incomplete. This checks configuration presence only: it does not invoke Bedrock or verify credentials, permissions, connectivity or regional model access. Existing Options validation still rejects incomplete configuration at startup.
- `RequestCorrelationMiddleware` accepts the existing bounded, safe caller correlation ID; otherwise it uses the current trace ID, then the request identifier. It sets `X-Correlation-ID` through `OnStarting`, retains the logging scope across exception handling and tags the activity. ProblemDetails use the distributed trace ID independently of an optional caller-provided correlation ID.
- `AddProblemDetails` trace customization is shared by MVC and the AI exception handler. Status-code pages are enabled outside `/api`, `/health` and `/openapi` in compatibility mode, preserving existing empty API binding/404 responses. Explicit legacy budget/capacity envelopes are unchanged.
- Engineering analysis validation now intentionally returns HTTP 400 ValidationProblemDetails with field-level `errors` and `traceId`, rather than its former single `{ error }` envelope. A transcript is required, the maximum is 50,000 characters, and mode must be defined. Validation runs before the workflow and returns all detected errors together.
- Singleton `AiMetrics` reuses the existing meter and records `ai.model.calls`, `ai.model.failures` and `ai.model.latency` (milliseconds) once per physical attempt, including retries/fallback. Caller cancellations count as attempts but not model failures. Chat token/cost emission remains in the usage ledger. Embeddings report known input tokens through the existing telemetry meter without a second ledger emission; metrics are not recorded again in controllers or logical chat completions.

## Controller-based HTTP layer

The Minimal API mapping extensions were replaced by ten `[ApiController]` classes deriving from `ControllerBase`: `ChatController`, `ToolsController`, `ConversationController`, `EngineeringAnalysisController`, `MeetingsController`, `ModelsController`, `JobsController`, `UsageController`, `DiagnosticsController` and `HealthController`. Section 3.1 adds `EmbeddingsController`. They use constructor injection, explicit body/route/query binding, attribute routing and typed responses. All 28 Module 2 method/route combinations remain registered in Development, with 22 in Production; embeddings adds one controller route in both environments. Rate limiting stays on the same actions, and all middleware and application/provider/infrastructure abstractions are retained.

`AddApi` registers `AddControllers`; `Program.cs` calls `MapControllers`. All nine obsolete `Endpoints/*Endpoints.cs` mapping files were removed. Development-only actions are excluded from MVC discovery with a small application-model convention, so they also disappear from production route metadata. SSE is written and flushed directly to the response and remains cancellable and unbuffered.

MVC and HTTP JSON options share the string-enum configuration. A result filter preserves the fixed `application/json` content type for DTO responses regardless of Accept negotiation, while leaving ProblemDetails, raw schema content and SSE untouched. JSON request binding retains application/json and +json media types; text/json remains unsupported as before. Implicit non-nullable required validation is suppressed so that missing/null fields reach the existing explicit validation rules and preserve their `{ error }` envelopes, except the explicitly updated engineering-analysis ValidationProblemDetails contract. Automatic model-binding errors retain the Production empty 400 response; unsupported media types retain 415. A narrow optional-query binder preserves the original 400 for empty, whitespace-only or repeated `simulated`/`limit` values, instead of MVC's normal null/first-value conversion. MVC's automatic client-error wrapping is disabled, preserving explicit error and ProblemDetails bodies. Framework-generated Development binding diagnostics now come from MVC; application validation envelopes and Production binding status/body compatibility are regression-tested.

The checkout previously had no Swagger/Scalar UI or OpenAPI generation. The migration adds only the built-in `Microsoft.AspNetCore.OpenApi` .NET 10 package and the Development-only `/openapi/v1.json` document. No UI package is required. Controller response attributes describe typed success/error results and the SSE `text/event-stream` event payload. Tests generate the document and check routes, request/response schemas, string enums and streaming metadata. This follows [ASP.NET Core's built-in OpenAPI support](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/aspnetcore-openapi?view=aspnetcore-10.0).

## Solution architecture

```text
src/
  EngineeringIntelligence.Api/             HTTP contracts, feature controllers, middleware, composition
  EngineeringIntelligence.Application/     EngineeringAnalysis, Meetings, Conversations, Chat prompts, Jobs
  EngineeringIntelligence.AI.Core/          Chat, Invocation, Resilience, Routing, Conversations,
                                           StructuredOutput, Accounting, Observability, Configuration
  EngineeringIntelligence.AI.Bedrock/       AWS configuration, request/response mapping, provider invocation
  EngineeringIntelligence.Infrastructure/  In-memory storage/cache, tools, jobs, file prompts, OTLP export
  EngineeringIntelligence.Tests/           Existing xUnit suite and additional unit/fake-SDK regressions
tests/
  EngineeringIntelligence.IntegrationTests/ HTTP contract tests with an in-process host and fake AI
Directory.Build.props                     Shared net10.0, nullable and implicit-usings settings
Directory.Packages.props                  Central package versions
.editorconfig                             Shared formatting
```

The existing test relocation into `src` was already present in the working tree and has been preserved. No microservices, databases, cloud resources or future course features were added.

```mermaid
graph TD
    Api --> Application
    Api --> Core[AI.Core]
    Api --> Bedrock[AI.Bedrock]
    Api --> Infrastructure
    Application --> Core
    Bedrock --> Core
    Infrastructure --> Application
    Infrastructure --> Core
```

AI.Core has no ASP.NET Core, AWS SDK, Application or Infrastructure dependency. Application depends only on AI.Core. AWS SDK integration is confined to AI.Bedrock. Infrastructure implements abstractions owned by their consumers: `IConversationStore` in Core, `IPromptProvider`, `IChatCacheService`, `IAiJobQueue` and `IAiJobStore` in Application. The API connects implementations through `AddAiCore`, `AddApplication`, `AddBedrockProvider`, `AddInfrastructure`, `AddApi` and `AddObservability`.

Folders express features and responsibilities; each library uses its project namespace. HTTP-only input contracts stay in Api/Contracts. Shared use-case inputs/results retain their existing JSON shapes and are serialized directly, avoiding duplicate DTO hierarchies.

## Refactoring assessment and implementation

The baseline built with zero warnings/errors and passed **72 tests**. Its API targeted .NET 10, while its tests targeted .NET 11. The main issues were a roughly 970-line startup file, a 536-line Bedrock chat service mixing prompts, conversation conversion, tool orchestration and provider streaming, AWS request construction in application workflows, repeated text-message construction, and all services living in the API assembly.

Other findings: streaming bypassed accounting; token/cost and capacity-wait instruments were declared without being recorded; provider exceptions reached HTTP handling; prompt v1/v2 system files were identical; Polly and Polly.Core were both referenced; AWS versions floated; job settings were repeatedly read from configuration; and exception-object logging could expose provider payloads. Existing singleton stores/queues already used locks/channels and the hosted worker already created a scope for scoped work. Those mechanisms were retained.

Implementation proceeded through baseline verification, library extraction, neutral models/provider mapping, workflow and infrastructure separation, shared accounting, feature endpoint/startup extraction, regression coverage and documentation. Builds and tests were run between major stages.

Major duplication removed:

- `ModelRequests.Text` constructs buffered, streaming, routed and summary text requests.
- `BedrockMessageMapper` and `BedrockDocumentMapper` own AWS message, schema and tool JSON conversion.
- `AiInvocationAccounting` owns per-attempt reservations, completion and unknown usage for buffered and streaming calls.
- `AiOperationObserver` shares operation tracing, status, logging, counters and duration recording.
- `AiUsageLedger.Complete` emits token/cost measurements once per reservation.
- v1/v2 meeting prompts share one unchanged system template; engineering, operational chat and conversation-summary prompts have explicit feature owners.
- HTTP provider, budget and capacity error translation is centralized in `AiExceptionHandler`; endpoint-specific legacy envelopes and SSE error handling are retained.

Removed/replaced classes: unused `CostAwareModelSelector`; empty `UnitTest1`; provider-named `IBedrockChatService` replaced by neutral `IChatService`; `BedrockChatService` split into reusable `ChatService`, injected tool instructions, provider mapping and `BedrockModelInvoker`; `BedrockConversationSummarizer` replaced by provider-neutral `ConversationSummarizer`. The Bedrock invoker, metered executor, resilience pipeline and existing telemetry instruments remain focused components, rather than parallel implementations. No working feature was removed.

## AI invocation pipeline

```text
HTTP validation/rate limit/correlation
  -> application use case or reusable chat/tool orchestration
  -> provider-neutral ModelRequest and model selection
  -> Bedrock request mapping
  -> total deadline -> circuit breaker -> bounded retry
  -> acquire concurrency permit -> attempt timeout
  -> budget reservation + model operation span
  -> shared singleton AWS client (SDK MaxErrorRetry = 0)
  -> record actual usage/cost, or retain an unknown reservation
  -> response mapping -> application result -> original HTTP contract
```

`AiResiliencePipeline` is the single buffered resilience policy implementation. Routed calls use a separate circuit per configured model, an overall routing deadline and routing-controlled fallback; the inner invoker does not also apply fallback. The provider's explicit `allowFallback` option retains the existing configured-fallback behavior. Ordinary chat, tools and summarisation retain their previous opt-in behavior: setting `FallbackModelId` alone does not enable fallback for them.

Retries surround individual provider attempts, never a whole engineering workflow or tool execution. Permits are released before retry delays. Budget/capacity rejection and caller cancellation are not retried or routed to another model. Failed attempts retain conservative reservations because usage may be unknown.

Streaming shares request construction, validation, capacity, accounting, tracing and a total deadline. It executes once and is never retried or replayed, even before its first chunk. It keeps the capacity lease until the stream is disposed. Usage metadata completes its reservation once; interrupted streams without usage remain unknown. Streaming does not apply buffered retry/circuit/fallback policies, preserving its distinct execution semantics.

`ai.invocations` counts logical model invocations once, independently of physical retries. `ai.operations` distinguishes `operation_type=model` (physical provider attempts), `request` (routed requests) and `tool` (tool executions). Engineering `modelCalls` remains the logical stage count: **Single 1, Chained 2, Parallel 4**, independent of retries. The parallel workflow extracts facts, runs risk/action stages concurrently, then generates its report. Structured extraction retains its one explicit repair invocation and aggregates both responses' token counts.

Tools are bounded to five model calls and eight executions. Assistant tool-use messages and user tool-result messages retain ordering and matching identifiers. History and summaries remain data, and operational instructions still require fresh tool results for current questions. Conversations retain pairwise context trimming, summary updates, per-conversation gates, preference history, sliding expiry and isolation.

## Extending existing features

**Model provider:** implement Core's `IModelInvoker` using neutral `ModelRequest`, `ModelResponse` and stream events. Map SDK objects and errors inside the provider assembly. Reuse `AiResiliencePipeline`, `AiConcurrencyLimiter` and `AiInvocationAccounting`; keep SDK-level retries disabled when the shared pipeline owns retries. Implement `IModelInvokerRegistry` if routing is needed. Register the implementation at the API composition root. No workflow changes should be required.

**AI workflow:** add a feature folder in Application, readable prompt definitions and a use case depending on `IChatService` or `IModelInvoker`. Pass cancellation through every asynchronous stage. Register it in `AddApplication`, add a thin controller action in Api/Controllers and test using a fake provider. Do not wrap a multi-step workflow in an automatic retry policy.

**Tool:** add its neutral description/schema in `EngineeringToolDefinitions`, implement its operational behavior in Infrastructure/Tools and add dispatch/argument validation in `EngineeringToolExecutor`. Maintain the same tool name across these locations, return a result for the originating tool-use ID and test invalid arguments, cancellation and bounded interaction. AWS-specific conversion remains unchanged.

Provider-neutral embeddings, cosine comparison, PostgreSQL/pgvector storage and semantic-search indexing/query endpoints are implemented. Evaluation capabilities remain unimplemented.

## Configuration and local startup

```powershell
dotnet restore EngineeringIntelligence.slnx
dotnet build EngineeringIntelligence.slnx
dotnet run --project src/EngineeringIntelligence.Api --launch-profile http
# http://localhost:5000/health
```

Install the .NET 10 SDK and configure AWS credentials using the existing AWS SDK credential chain (for example your existing profile or environment). No credentials belong in appsettings or source control. The default region remains `ap-southeast-2`, chat model remains `apac.amazon.nova-micro-v1:0`, and routed model IDs/enabled flags remain unchanged. Real model endpoints require the existing account's model permissions and incur normal provider charges.

| Section | Responsibility |
|---|---|
| `Bedrock` | `Region`, `ChatModel`; legacy section also binds neutral `ChatModelOptions` |
| `ModelRouting` | Enabled models/capabilities, strategy inputs, simulation mode and routing deadline |
| `AiResilience` | Retry count/delay, attempt/total timeouts, circuit settings and opt-in fallback ID |
| `AiCostManagement` | Model pricing, token reservation estimates, daily/monthly budgets and output default |
| `ConversationMemory` | History message/token limits, expiry, summaries and summary length |
| `AiLimits` | HTTP requests/minute, shared provider concurrency, queue size and wait timeout |
| `AiJobs` | Queue/worker settings, job retention/deadline, simulation delay and bounded capacity retry |
| `OTEL_*` environment variables | Existing OpenTelemetry exporter settings and export interval |

Existing configuration keys and environment override conventions are preserved (`Bedrock__ChatModel`, etc.). Important provider, resilience, pricing, conversation, capacity and queue settings are validated. Job worker/deadline/retry clamping is retained. New stores, caches and ledgers are not persistent: restarting the API clears conversations, cached answers, jobs and budget usage, as before.

Package versions are centralized. AWS is pinned to the already-resolved `4.1.100.1`; Polly remains `8.9.1` and OpenTelemetry remains `1.22.0`. Redundant Polly.Core and duplicate prompt-copy entries were removed. New Microsoft.Extensions references and ASP.NET testing support target the existing .NET 10 platform; no unrelated major package upgrade was performed.

## API inventory and compatibility

JSON uses the existing web/camel-case serialization and string enum names. Validation limits, default modes, endpoint names, response fields and existing success/error status codes are retained. DTO definitions live with the consuming feature; HTTP-only envelopes are strongly typed in `Api/Contracts/HttpResponses.cs`.

| Method and path | Request → response contract |
|---|---|
| `GET /health` | → `{ status }` |
| `POST /api/ai/chat` | `{ prompt }` → `ChatResponse` (response, modelId, token counts, latencyMs, stopReason) |
| `POST /v1/embeddings` | `{ text }` → `EmbeddingResponse` (modelId, dimensions, inputTokens, durationMs, embedding) |
| `POST /api/embeddings` | Generation alias with the same contract as `/v1/embeddings` |
| `POST /api/embeddings/compare`, `POST /v1/embeddings/compare` | `{ text1, text2 }` → `{ cosineSimilarity, cosineDistance, dimensions }` |
| `POST /api/semantic-search/documents` | `{ id, title, content }` → `{ id, title, indexed }` |
| `POST /api/semantic-search/search` | `{ query, topK?, minimumScore? }` → `SemanticSearchResponse` |
| `POST /api/search/keyword` | `{ query, topK?, filters? }` → `KeywordSearchResponse` with lexical scores, ranks, metadata and sources |
| `POST /api/search/hybrid` | `{ query, topK?, filters?, includeDiagnostics? }` → fused results, partial status and optional RRF diagnostics |
| `POST /api/ai/chat/stream` | `{ prompt }` → SSE `ChatStreamEvent`: delta, stop, usage, completed/error |
| `POST /api/ai/chat/cached` | `{ prompt }` → `{ response, cached }` |
| `POST /api/ai/chat/tools` | `{ message }` → `ToolChatResponse` with tool execution results and token counts |
| `POST /api/ai/chat/routed` | `RoutedChatRequest` → `RoutedChatResponse` (selected/executed models, complexity, strategy, fallback and simulation flags) |
| `GET /api/ai/models` | → enabled `ModelDefinition[]` |
| `POST /api/ai/routing/preview` | `RoutedChatRequest` → `ModelRoutingDecision` with selected/fallback model definitions |
| `POST /api/engineering/analyse` | `{ transcript, mode=Parallel }` → `EngineeringAnalysisResponse` (workflowId, mode, report, modelCalls, duration, stages) |
| `POST /api/meetings/summarise` | `{ transcript, promptVersion=v1 }` → `MeetingSummaryResponse` |
| `POST /api/meetings/summarise/structured` | `{ transcript }` → `StructuredMeetingResponse`, including summary, decisions, action items, risks and repair flag |
| `POST /api/ai/conversations` | → 201 `CreateConversationResponse` and Location |
| `POST /api/ai/conversations/{conversationId:guid}/messages` | `{ message }` → `ConversationChatResponse` with context/history usage and tool executions |
| `GET /api/ai/conversations/{conversationId:guid}` | → `ConversationHistoryResponse` |
| `DELETE /api/ai/conversations/{conversationId:guid}` | → 204 |
| `POST /api/ai/jobs` | `RoutedChatRequest` → 202 `{ jobId, status, createdAt, statusUrl, resultUrl }` |
| `GET /api/ai/jobs/{jobId:guid}` | → `AiJobSnapshot` |
| `GET /api/ai/jobs/{jobId:guid}/result` | → completed `{ jobId, status, durationMs, result }`, 202 pending or 409 failed/cancelled |
| `DELETE /api/ai/jobs/{jobId:guid}` | → cancelled snapshot or 409 terminal-state error |
| `GET /api/ai/usage/summary?simulated=false` | → `AiUsageReport` with daily/monthly totals |
| `GET /api/ai/usage/records?simulated=false&limit=100` | → `AiUsageRecord[]` |
| `GET /api/ai/usage/pricing` | → `ModelPricing[]` |
| `GET /api/ai/limits/status` * | → permit/queue/successful/failed lease counters |
| `POST /api/ai/limits/concurrency-test` * | → delayed completion message |
| `POST /api/ai/limits/test` * | → rate-limited accepted message |
| `POST /api/ai/routing/simulate-fallback` * | `RoutedChatRequest` → simulated `RoutedChatResponse` (requires simulation mode) |
| `POST /api/ai/resilience/simulate/{scenario}` * | → `AiSimulationResult` |
| `GET /api/debug/meeting-schema` * | → JSON schema |

\* Development-only routes, unchanged. There are 36 controller route/method combinations in Development and 30 in Production, plus the two framework health-probe routes in both environments. Authentication remains unchanged. The controller migration adds the Development-only framework documentation route `GET /openapi/v1.json`, separately from the controller routes.

## Testing

```powershell
dotnet test EngineeringIntelligence.slnx
dotnet format EngineeringIntelligence.slnx --no-restore --verify-no-changes
dotnet publish src/EngineeringIntelligence.Api -c Release -o artifacts/publish
```

Current validation: Release solution build succeeded with **0 warnings and 0 errors**; **267 unit/fake-SDK tests and 159 integration tests passed (426 total)** with the opt-in local PostgreSQL connection enabled. Integration coverage includes 140 HTTP tests and 19 real PostgreSQL tests; default runs skip the database tests without a configured connection. Hybrid tests verify RRF, partial failures, timeouts, cancellation, tenant/metadata restrictions, internal candidate depth and concurrent independent PostgreSQL backends. Automated embeddings are fake: no test calls AWS. Postman JSON was validated; live Bedrock comparisons, Postman UI execution, live Grafana delivery and production authentication remain manual/unverified. The launch profile stays on port 5000.

Tests use fake AI providers or an overridden AWS client with dummy credentials. They do not contact Bedrock, require real AWS credentials or incur model charges. Coverage includes workflow stage counts/concurrency/cancellation, provider/tool mapping, retry/fallback/capacity/budget accounting, streaming cancellation and non-replay, JSON validation, prompt escaping, conversation isolation/trimming, routing, DI, route inventory and HTTP contracts. HTTP tests omit background/exporter hosted services; worker behavior is covered separately in the existing fake-SDK tests.

## Grafana observability

Keep the existing Docker collector/Grafana/Loki/Tempo/Prometheus container running with its current volumes and dashboards. This repository does not contain its compose file, so the refactor does not create or replace that container. The API exports logs, metrics and traces to **`http://localhost:4318`** using **HTTP/protobuf**. Set `OTEL_EXPORTER_OTLP_ENDPOINT` and `OTEL_EXPORTER_OTLP_PROTOCOL` to override it. The launch profile previously used 4317/gRPC and now matches the requested 4318 endpoint. The service name remains `engineering-intelligence-api`.

In Grafana, use the existing Prometheus data source for the `ai.invocations`, `ai.operations`, `ai.operation.duration`, `ai.model.calls`, `ai.model.failures`, `ai.model.latency`, `ai.tokens.input`, `ai.tokens.output`, `ai.cost.usd`, `ai.retries`, `ai.fallbacks`, budget/rate/concurrency counters and concurrency gauges (Prometheus may normalize dots to underscores). Use Tempo to inspect `EngineeringIntelligence.AI` spans and retry/fallback events. Use Loki for structured operation logs and correlate via trace ID and `X-Correlation-ID`. The correlation ID is a log/span field, never a metric dimension. Collector unavailability does not block application startup; exporter delivery remains best effort.

## Design decisions, changes and remaining debt

- Shared result/use-case contracts avoid mechanical HTTP/domain copies while keeping HTTP dependencies out of libraries. Public C# namespaces changed with the new project ownership; external JSON contracts did not.
- The existing buffered pipeline, per-model circuit isolation, conservative unknown-cost reservation and explicit fallback behavior were retained. Streaming now participates in budgets, cost/token metrics and total timeouts; a stream that previously bypassed an exhausted budget is now rejected. This closes an accounting gap and is an intentional operational behavior change.
- Token/cost and capacity-wait metrics now emit measurements; metric names stay unchanged. Safe correlation-header propagation was added. Application logs no longer attach provider exception objects or payloads.
- v1/v2 meeting system prompt contents are shared unchanged; v3's internal file name is normalized. Prompt files still ship with build/publish output.
- Storage and budget state remain process-local. Conversation history can grow in storage even though model context is bounded. Cache stampede prevention, job persistence and ledger retention were not added during this refactor.
- Tool implementations retain their existing demonstration data; they are not live service integrations. Fresh tool execution does not make that fixture data a live production feed.
- Generic chat's existing fallback opt-in and streaming's lack of automatic retries/fallback remain deliberate compatibility choices. Provider-specific SDK interfaces are public only inside the provider library; Application/Core never consume them.
- The existing test SDK prints a `VSTEST_ARTIFACTS_DIRECTORY` advisory. Package upgrades solely to remove that advisory were deferred. No live AWS or end-to-end Grafana validation is implied by fake-provider tests.

## Postman regression checklist

Use the existing collection against `http://localhost:5000`; no collection file was present in this checkout. Live AI requests incur normal charges; run those manually only in your configured AWS environment.

- [ ] Legacy health retains its JSON response; live/ready probes return their plain-text status without model calls. Chat retains all response fields; caller correlation IDs are echoed, and ProblemDetails include the trace ID.
- [ ] Engineering analysis returns field-based ValidationProblemDetails for missing/oversized transcripts or invalid modes; the maximum transcript length is 50,000. Other validation envelopes are retained.
- [ ] Engineering Single/Chained/Parallel return 1/2/4 logical model calls and the expected stage order.
- [ ] Meeting v1/v2 summaries and structured v3 extraction retain their formats; invalid structured output gets at most one repair.
- [ ] Streaming emits delta/stop/usage/completed; disconnect releases capacity; partial output is never replayed.
- [ ] Cached chat reports `cached=false` then `true`; interrupted answers are not cached.
- [ ] Tools retrieve service/deployment/incident data, preserve IDs and stop at interaction limits.
- [ ] Conversations retain preferences, resolve follow-up references, refresh operational tools, trim/summarize context, stay isolated and delete correctly.
- [ ] Routing preview respects capabilities/strategy; routed chat honors enabled models and eligible fallback. Simulation routes remain Development-only.
- [ ] Jobs submit, poll, complete/fail/cancel and expire; queue rejection retains 429 and Retry-After.
- [ ] Rate, concurrency and budget rejection retain 429; retries/fallback produce one ledger record per physical attempt and no repeated tool execution.
- [ ] Usage/pricing endpoints and existing Grafana dashboards show tokens/costs, retries, failures, capacity and correlated spans/logs without raw model content.
