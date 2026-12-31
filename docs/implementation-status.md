# Implementation status

Source inspection snapshot: 2026-12-31. Includes current working-tree additions; implementation presence is not a claim of runtime verification. The Section 4.2 audit compiled the solution and inspected PostgreSQL metadata using read-only queries; no automated tests or external AI calls were performed. Endpoint/service mappings live in [architecture](architecture.md), storage in [database](database.md), and navigation in [project structure](project-structure.md).

## Implemented AI capabilities

Paths below are under `src/`.

| Capability | Existing behavior and implementation |
|---|---|
| Text and streaming chat | Complete responses and SSE events through Core `Chat/ChatService.cs` and `Invocation/StreamingModelExecutor.cs`; Bedrock SDK adaptation in Bedrock `Invocation/` and `Mapping/`. |
| Tool calling | Bounded loop: at most five model calls/eight tool executions. Application `Tools/EngineeringToolDefinitions.cs` exposes service status, deployment history and incident lookup; Infrastructure `Tools/EngineeringTools.cs` returns fixed demonstration data. |
| Conversation memory | Context limits, token estimation, expiry and optional generated summaries; Application `Conversations/`, Core `Conversations/`, Infrastructure memory store. Message flow uses tool-capable chat. |
| Meeting summaries | Prompt v1/v2 text summaries; structured v3 prompt with generated JSON schema, parsing and validation. Application `Meetings/`, `Prompts/MeetingSummary/`. |
| Engineering analysis | Single report; chained facts → report; parallel mode facts → concurrent risks/actions → report. Application `EngineeringAnalysis/EngineeringAnalysisWorkflow.cs`. |
| Model routing/fallback | Capability/complexity selection, configurable cost/latency/quality strategy, routed invocation and simulation. Core `Routing/`. Routed HTTP chat accepts text only, although preview can evaluate other capability requirements. |
| Embeddings/comparison | Titan Text Embeddings V2, configurable 256/512/1024 dimensions and normalization; pairwise cosine comparison. Bedrock `Embeddings/TitanEmbeddingService.cs`, Application `Embeddings/EmbeddingComparisonService.cs`. |
| Document retrieval | Tenant-scoped ingestion, cosine semantic search and metadata filtering; English keyword search; weighted reciprocal rank fusion with branch timeouts/partial results; keyword or Bedrock LLM reranking. Application `Embeddings/`, `KeywordSearch/`, `HybridSearch/`, `Reranking/`. |
| Retrieval evaluation | Semantic/keyword/hybrid/reranked strategies, precision/recall/MRR/nDCG, latency summaries, dataset benchmarking, quality gates and version comparisons. Application `Evaluation/`, Core `Evaluation/`. |
| Embedding lifecycle | Version configurations, whole-document/fixed-size chunking, content hashing, durable resumable leased jobs, source reconciliation, per-version indexes, revision-bound evaluation evidence and activation/rollback. Application `Embeddings/`, Infrastructure `Embeddings/` and `Jobs/ReindexWorker.cs`. |
| Response caching | Basic complete-response memory cache; separate Redis exact + PostgreSQL semantic answer cache with scope/version identity, eligibility/match validation, request coalescing, invalidation, TTL cleanup, evaluation and avoided-cost telemetry. Application/Infrastructure `SemanticCaching/`; Infrastructure `Caching/ChatCacheService.cs`. |
| Background chat | Bounded queue, worker execution, status/results, cancellation, timeout and retention cleanup. Application/Infrastructure `Jobs/`. |
| AI operations | Retry/circuit breaker/timeouts, concurrency queue, HTTP rate limiting, budget reservation, token/cost records, tracing/metrics and failure simulation. Core `Resilience/`, `Accounting/`, `Observability/`; API configuration/middleware; Infrastructure `Observability/`. |

## Configuration and practical limits

`EngineeringIntelligence.Application/Rag/` implements hybrid retrieval, optional reranking, bounded/deduplicated context, grounded prompts and source attribution behind `POST http://localhost:5000/api/rag/ask`. Defaults are `topK: 5`, `enableReranking: true`, `includeSources: true`; the earlier `useReranking` alias remains supported. Existing Module 2 invocation and Module 3 retrieval/versioning infrastructure are reused. See the consolidated [Section 4.2 guide](section-4.2/README.md) for contracts, configuration, metadata handling, exact backfill/Postman requests, SQL inspection, all eighteen acceptance scenarios and limitations.

Read-only database inspection found nine populated metadata objects and nine valid active `v1` Titan V2 whole-document embeddings at 1024 dimensions. Orion's three legacy vector columns are NULL by design with versioned ingestion. Development now enables versioned retrieval; legacy search excludes NULL vectors to prevent reading NULL similarity scores. Six older revision markers can be reconciled through the existing reindex endpoint without regenerating matching vectors. No metadata backfill or migrations are required. Live RAG answers and reindex execution remain unverified; automated tests were left unchanged and not run.

The requirement references supplied C# definitions, but none accompany it in the repository; contract shapes follow existing application records. Existing retrieval mapping limits for future adapters:

- `SearchCandidate` preserves document/chunk IDs, title, content, score and optional metadata through semantic and keyword candidate retrieval. Legacy whole-document retrieval uses the stored document ID as its chunk ID.
- `HybridSearchResult` preserves document/chunk IDs, title, content, optional metadata and fusion score. Its semantic/keyword ranks, branch scores and fusion contributions have no dedicated `RagEvidence` fields. Chunk IDs are unique within each embedding version; hybrid retrieval pins both branches to the selected version.
- `RerankedResult` has chunk ID, content and both scores (`RelevanceScore` maps to `RerankScore`), but omits document ID/title/metadata; retain original candidates to recover them. `OriginalRank` and `NewRank` have no dedicated evidence fields.
- Keyword result `Rank` and response-level timings, counts, partial/failure state, diagnostics and reranker/fallback details are not evidence fields. RAG preserves hybrid partial-result behavior and the existing reranking fallback.

- `EngineeringIntelligence.Api/appsettings.json` disables `EmbeddingVersioning.Enabled` and `SemanticCache.Enabled` in base configuration; `appsettings.Development.json` enables versioning and requires the existing lifecycle schema/active profile. Lifecycle routes additionally require Development and versioning enabled. Cache administration/evaluation/ask routes are Development-only; disabled caching still permits uncached generation through ask. Enabled caching requires a usable active embedding version and the cache migration.
- `docker-compose.yml` has an optional `api` profile that enables semantic caching and supplies local DB/Redis endpoints; it does not apply the ordered migrations or enable embedding versioning. Host configuration can override repository defaults.
- Default chat uses configured Nova Micro; the routing catalog enables only Micro, with Lite/Pro disabled. Model capability declarations do not implement image input in the existing routed chat endpoint. Model access, credentials and inference-profile availability remain environmental requirements.
- `Infrastructure/Embeddings/DevelopmentTenantContext.cs` resolves explicit `Lab:TenantId` only in Development; `SemanticCaching/DevelopmentCacheIdentityContext.cs` is also a development identity implementation. There is no registered production authenticated tenant resolver, authentication/authorization middleware, tenant provisioning or PostgreSQL row-level security.
- Conversations, chat jobs/results, basic cache and usage/budget ledger are process-local and reset with the process. Durable embedding reindex jobs are separate PostgreSQL records. Tool data is illustrative rather than connected operational data.
- Readiness checks only the presence of Bedrock region/model configuration (`Api/HealthChecks/BedrockReadinessHealthCheck.cs`); it does not prove provider, PostgreSQL or Redis connectivity. Liveness has no dependency checks.
- Retrieval endpoints return ranked documents/chunks; `/api/rag/ask` adds grounded answer generation. Semantic-cache ask continues generating using its own prompt and question.
- Tests exist in `EngineeringIntelligence.Tests/` and `tests/EngineeringIntelligence.IntegrationTests/`, including infrastructure and optional live coverage. Their current pass/fail state and external service readiness were not assessed here.
