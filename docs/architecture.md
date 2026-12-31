# Existing architecture

Source snapshot: 2026-12-31, including current uncommitted implementations. This is a code reference, not evidence of deployed configuration or successful execution. See [project structure](project-structure.md) for navigation, [database](database.md) for storage, and [implementation status](implementation-status.md) for capability limits.

## Composition and dependencies

All projects target .NET 10 (`Directory.Build.props`). `src/EngineeringIntelligence.Api/Program.cs` composes `AddAiCore`, `AddApplication`, `AddBedrockProvider`, `AddInfrastructure`, and `AddApi`; their `ServiceRegistration.cs` files are the authoritative dependency injection maps.

| Project (under `src/`) | Responsibility | Project references |
|---|---|---|
| `EngineeringIntelligence.Api` | ASP.NET Core controllers, HTTP contracts, validation, error handling, health and rate limiting | Core, Application, Bedrock, Infrastructure |
| `EngineeringIntelligence.Application` | Use cases, prompts, workflows, retrieval orchestration, evaluation and cache policies | Core |
| `EngineeringIntelligence.AI.Core` | Provider-neutral model contracts, chat, routing, accounting, resilience, embedding/retrieval abstractions | None |
| `EngineeringIntelligence.AI.Bedrock` | AWS SDK mapping, model invocation and Titan embeddings | Core |
| `EngineeringIntelligence.Infrastructure` | PostgreSQL/pgvector, Redis, file providers, in-memory stores, tools, workers and telemetry export | Core, Application |

## Execution paths and reusable components

Paths below are relative to `src/`; folder names match feature names.

| Concern | Reusable contracts and implementation locations |
|---|---|
| Model calls | Core `Invocation/ModelContracts.cs` defines `IModelInvoker`/registry contracts and neutral request/response types. Bedrock `Invocation/BedrockModelInvoker.cs`, `ResilientBedrockInvoker.cs`, `MeteredBedrockExecutor.cs` and `Mapping/` adapt SDK calls. Core `Invocation/StreamingModelExecutor.cs` handles streaming. |
| Chat and tools | Core `Chat/IChatService.cs`, `ChatService.cs`; `IToolExecutor` in Core `Invocation/ModelContracts.cs`; Application `Tools/EngineeringToolDefinitions.cs`; Infrastructure `Tools/EngineeringToolExecutor.cs`. |
| Routing | Core `Routing/ModelCatalog.cs`, `RequestClassifier.cs`, `ModelRouter.cs`, `RoutedChatService.cs`: classify/select models and orchestrate fallback. |
| AI safeguards | Core `Resilience/` supplies Polly pipelines and `AiConcurrencyLimiter`; `Accounting/` supplies budget reservation, costs, usage ledger and request usage capture. |
| Conversation memory | Application `Conversations/IConversationService.cs`, `ConversationService.cs`, `ConversationSummarizer.cs`; Core `Conversations/` supplies store, summarizer, token estimator and context-builder contracts; Infrastructure `Conversations/InMemoryConversationStore.cs`. |
| Prompts and structured output | Application `Meetings/IPromptProvider.cs`; Infrastructure `Prompts/FilePromptProvider.cs`; Core `StructuredOutput/StructuredOutputParser.cs`; Application `Meetings/MeetingSummaryValidator.cs`. |
| Embeddings and retrieval | Core `Embeddings/` defines `IEmbeddingService`, `IVectorStore`, `ITenantContext`, version repositories/resolver and metadata contracts. Bedrock `Embeddings/TitanEmbeddingService.cs`; Application `Embeddings/SemanticSearchService.cs`, `EmbeddingComparisonService.cs`. |
| Versioned indexing | Application `Embeddings/EmbeddingVersioningContracts.cs` defines `IEmbeddingIndexStore`; `VersionedIndexingService.cs`, `EmbeddingChunker.cs`, `ContentHashService.cs`, `ReindexJobProcessor.cs`, `EmbeddingRetrievalContext.cs` coordinate indexing and pinned retrieval profiles. Infrastructure `Embeddings/PostgresEmbeddingVersionRepository.cs` and partial `PostgresEmbeddingIndexStore.cs` implement persistence. |
| Search composition | Application `KeywordSearch/KeywordSearchService.cs`, `HybridSearch/HybridSearchService.cs`, `IRankFusionService.cs`, `ReciprocalRankFusionService.cs`; Infrastructure `HybridSearch/` adapters and `KeywordSearch/PostgresKeywordRetriever.cs`. Core `Reranking/IReranker.cs`; Application `Reranking/RerankingService.cs`, `BedrockLlmReranker.cs`; Core `Reranking/KeywordReranker.cs`. |
| RAG | Application `Rag/` supplies contracts, `RagRetriever`, `RagContextBuilder`, `RagPromptBuilder`, `RagOrchestrator` and validated `RagOptions`. Reuses hybrid search, optional configured reranking, the existing token estimator for bounded/deduplicated source context, `PromptTemplate` and `IChatService.GenerateRagAnswerAsync` through the shared instrumented model path. Sources come only from included evidence and may be suppressed independently of retrieval. Ingestion pipeline remains a contract only. |
| Retrieval evaluation | Core `Evaluation/IRetrievalStrategy.cs`, `RetrievalMetricsCalculator.cs`; Application `Evaluation/` strategies, `RetrievalEvaluationService.cs`, `EmbeddingVersionComparisonService.cs`, quality gates; Infrastructure `Evaluation/FileEvaluationDatasetStore.cs`. |
| Response caching | Application `Chat/IChatCacheService.cs` → Infrastructure `Caching/ChatCacheService.cs` (memory). Separate Application `SemanticCaching/SemanticCacheContracts.cs` abstractions → `SemanticCacheService.cs`; Infrastructure `SemanticCaching/` provides Redis exact cache, PostgreSQL repository, context resolution and cleanup. |
| Background chat jobs | Application `Jobs/JobAbstractions.cs` defines service/queue/store contracts; Infrastructure `Jobs/AiJobQueue.cs`, `AiJobStore.cs`, `AiJobWorker.cs`, `AiJobCleanupWorker.cs`. Durable embedding jobs use separate `ReindexWorker.cs`. |

Legacy ingestion embeds title + newline + content before writing through `IVectorStore`. Versioning-enabled ingestion saves source content and queues durable work; retrieval resolves a version/profile before embedding queries. Hybrid retrieval runs semantic and keyword branches, fuses ranks, and can return partial results; reranking consumes candidates afterward.

Semantic caching follows eligibility/context resolution → Redis exact lookup → PostgreSQL vector candidates and match validation → model generation on miss. It coalesces concurrent identical requests and fences invalidation with owner generations. Cache infrastructure failures can fall back to generation. This endpoint generates from its configured prompt/question; it does not retrieve source documents for a RAG prompt.

## HTTP endpoint map

Controller filenames below are in `src/EngineeringIntelligence.Api/Controllers/`. Braces denote route parameters. All routes in a row share the stated prefix; `DEV` means removed outside Development by `Configuration/DevelopmentOnlyAttribute.cs`.

| Controller | Routes | Service/component |
|---|---|---|
| `ChatController.cs` | POST `/api/ai/chat`, `/api/ai/chat/stream` | `IChatService` (stream uses SSE) |
| `ChatController.cs` | POST `/api/ai/chat/routed`; `/api/ai/chat/cached` | `RoutedChatService`; `IChatCacheService` |
| `ChatController.cs` | POST `/api/ai/routing/simulate-fallback` (DEV) | `RoutedChatService`, requires simulation mode |
| `ToolsController.cs` | POST `/api/ai/chat/tools` | `IChatService.ChatWithToolsAsync` |
| `ModelsController.cs` | GET `/api/ai/models`; POST `/api/ai/routing/preview` | `ModelCatalog`; `ModelRouter` |
| `ConversationController.cs` | POST `/api/ai/conversations`; GET/DELETE `/api/ai/conversations/{conversationId}`; POST `/api/ai/conversations/{conversationId}/messages` | `IConversationService` |
| `MeetingsController.cs` | POST `/api/meetings/summarise`, `/api/meetings/summarise/structured` | `IMeetingSummaryService`; `StructuredMeetingService` |
| `EngineeringAnalysisController.cs` | POST `/api/engineering/analyse` | `IEngineeringAnalysisWorkflow` |
| `JobsController.cs` | POST `/api/ai/jobs`; GET/DELETE `/api/ai/jobs/{jobId}`; GET `/api/ai/jobs/{jobId}/result` | `AiJobService`, `IAiJobStore` |
| `UsageController.cs` | GET `/api/ai/usage/summary`, `/records`, `/pricing` | `AiUsageLedger`, `AiCostOptions` |
| `EmbeddingsController.cs` | POST `/api/embeddings`, `/api/embeddings/compare`; aliases `/v1/embeddings`, `/v1/embeddings/compare` | `IEmbeddingService`; `IEmbeddingComparisonService` |
| `SemanticSearchController.cs` | POST `/api/semantic-search/documents`, `/api/semantic-search/search` | `ISemanticSearchService` |
| `SearchController.cs` | POST `/api/search/keyword`, `/hybrid`, `/rerank` | `IKeywordSearchService`; `IHybridSearchService`; hybrid candidates + `RerankingService` |
| `RagController.cs` | POST `/api/rag/ask` | `IRagOrchestrator`; question/TopK validation and the shared AI rate limiter |
| `EmbeddingVersionsController.cs` | GET/POST `/api/embedding-versions`; GET `/active`, `/{version}/progress`; POST `/{version}/reindex`, `/{version}/activate`, `/{version}/rollback` (DEV) | `IEmbeddingIndexStore`, trusted `ITenantContext` |
| `RetrievalEvaluationController.cs` | POST `/api/evaluation/retrieval/run`, `/benchmark`, `/benchmark-dataset`, `/compare-versions`, `/metrics` (DEV) | `RetrievalEvaluationService`, `IEvaluationDatasetStore`, `EmbeddingVersionComparisonService`, `RetrievalMetricsCalculator` |
| `SemanticCacheController.cs` | POST `/api/semantic-cache/ask`, `/evaluate`; GET `/stats`, `/entries`; DELETE `/entries`, `/entries/{id}` (DEV) | `ISemanticCacheService`, `SemanticCacheEvaluationService`, `ISemanticCacheRepository`, `CacheInfrastructureGuard` |
| `DiagnosticsController.cs` | GET `/api/ai/limits/status`; POST `/api/ai/limits/concurrency-test`, `/api/ai/limits/test`, `/api/ai/resilience/simulate/{scenario}`; GET `/api/debug/meeting-schema` (DEV) | `AiConcurrencyLimiter`, `AiFailureSimulator`, `StructuredOutputParser` |
| `HealthController.cs`, `Program.cs` | GET `/health`, `/health/live`, `/health/ready` | Static health; liveness; configuration-only `HealthChecks/BedrockReadinessHealthCheck.cs` |

Development also maps OpenAPI at `/openapi/v1.json`. API DTOs are in `Contracts/`, Application feature folders, and Core `Models/`/`Evaluation/`. Controller attributes identify rate-limited operations; `Configuration/ApiServiceRegistration.cs` defines the shared token bucket. `Middleware/RequestCorrelationMiddleware.cs` and `Services/AiExceptionHandler.cs` provide correlation and centralized error mapping. Infrastructure `Observability/ObservabilityRegistration.cs` configures OpenTelemetry and OTLP export with local collector defaults and environment overrides.
