# Implementation status

Source inspection snapshot: 2026-12-31. Includes current working-tree additions; implementation presence is not a claim of runtime verification. No tests, builds, database inspection or external API calls were performed for this documentation. Endpoint/service mappings live in [architecture](architecture.md), storage in [database](database.md), and navigation in [project structure](project-structure.md).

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

Section 4.1 adds application-only contracts in `EngineeringIntelligence.Application/Rag/`. Requests default to five results, no metadata filters and reranking disabled. Evidence keeps string document/chunk IDs, title, content, source metadata and separate retrieval/optional reranking scores. Context evidence, prompt evidence and response sources default to empty collections. `RagPrompt` wraps the existing provider-neutral `PromptTemplate`; `RagIngestionRequest` wraps `IndexDocumentRequest`. Trusted tenant identity remains the responsibility of future implementations via `ITenantContext`, not caller-supplied request fields. No orchestration, ingestion, endpoints, registrations or schema changes are included.

The requirement references supplied C# definitions, but none accompany it in the repository; contract shapes follow existing application records. Existing retrieval mapping limits for future adapters:

- `SearchCandidate` has the necessary evidence fields, but legacy semantic candidate retrieval currently drops title/metadata when constructing candidates. The semantic search response has metadata/title but no distinct chunk ID.
- `HybridSearchResult` has document/chunk IDs, content and fusion score, but omits title/metadata. Its semantic/keyword ranks, branch scores and fusion contributions have no dedicated `RagEvidence` fields.
- `RerankedResult` has chunk ID, content and both scores (`RelevanceScore` maps to `RerankScore`), but omits document ID/title/metadata; retain original candidates to recover them. `OriginalRank` and `NewRank` have no dedicated evidence fields.
- Keyword result `Rank` and response-level timings, counts, partial/failure state, diagnostics and reranker/fallback details are not evidence fields. No adapters are implemented in Section 4.1.

- `EngineeringIntelligence.Api/appsettings.json` disables `EmbeddingVersioning.Enabled` and `SemanticCache.Enabled` by default. Lifecycle routes additionally require Development and versioning enabled. Cache administration/evaluation/ask routes are Development-only; disabled caching still permits uncached generation through ask. Enabled caching requires a usable active embedding version and the cache migration.
- `docker-compose.yml` has an optional `api` profile that enables semantic caching and supplies local DB/Redis endpoints; it does not apply the ordered migrations or enable embedding versioning. Host configuration can override repository defaults.
- Default chat uses configured Nova Micro; the routing catalog enables only Micro, with Lite/Pro disabled. Model capability declarations do not implement image input in the existing routed chat endpoint. Model access, credentials and inference-profile availability remain environmental requirements.
- `Infrastructure/Embeddings/DevelopmentTenantContext.cs` resolves explicit `Lab:TenantId` only in Development; `SemanticCaching/DevelopmentCacheIdentityContext.cs` is also a development identity implementation. There is no registered production authenticated tenant resolver, authentication/authorization middleware, tenant provisioning or PostgreSQL row-level security.
- Conversations, chat jobs/results, basic cache and usage/budget ledger are process-local and reset with the process. Durable embedding reindex jobs are separate PostgreSQL records. Tool data is illustrative rather than connected operational data.
- Readiness checks only the presence of Bedrock region/model configuration (`Api/HealthChecks/BedrockReadinessHealthCheck.cs`); it does not prove provider, PostgreSQL or Redis connectivity. Liveness has no dependency checks.
- Retrieval returns ranked documents/chunks. No general retrieval-augmented answer-generation pipeline is wired into the retrieval endpoints; semantic-cache ask generates using its prompt and question.
- Tests exist in `EngineeringIntelligence.Tests/` and `tests/EngineeringIntelligence.IntegrationTests/`, including infrastructure and optional live coverage. Their current pass/fail state and external service readiness were not assessed here.
