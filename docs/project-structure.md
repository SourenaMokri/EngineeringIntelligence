# Repository navigation

Start with [architecture](architecture.md) for project dependencies, reusable components and endpoint mappings. Use [database](database.md) for schema details and [implementation status](implementation-status.md) for feature flags and limitations. Paths below are repository-relative.

| Path | Locate here |
|---|---|
| `EngineeringIntelligence.slnx` | Five runtime projects and both test projects |
| `Directory.Build.props`, `Directory.Packages.props` | Shared .NET 10/compiler settings and central NuGet versions |
| `src/EngineeringIntelligence.Api/Program.cs` | Composition root, middleware order, controller/health/OpenAPI mapping |
| `src/EngineeringIntelligence.Api/Configuration/ApiServiceRegistration.cs` | MVC conventions, JSON serialization, rate limiting, exception handling and readiness registration |
| `src/EngineeringIntelligence.Api/Controllers/`, `Contracts/` | HTTP routes and transport DTOs |
| `src/EngineeringIntelligence.Api/appsettings.json`, `appsettings.Development.json` | Provider, budgets, limits, retrieval/cache/versioning options and development tenant |
| `src/EngineeringIntelligence.Api/Properties/launchSettings.json` | Local launch configuration |
| `src/EngineeringIntelligence.AI.Core/` | Shared AI contracts and algorithms: `Invocation/`, `Chat/`, `Routing/`, `Accounting/`, `Resilience/`, `Conversations/`, `Embeddings/`, `Evaluation/`, `Reranking/`, `Observability/` |
| `src/EngineeringIntelligence.AI.Bedrock/` | Provider implementation: `Invocation/`, `Mapping/`, `Embeddings/`, `Configuration/` |
| `src/EngineeringIntelligence.Application/` | Feature services: `Meetings/`, `EngineeringAnalysis/`, `Conversations/`, `Embeddings/`, `KeywordSearch/`, `HybridSearch/`, `Reranking/`, `Evaluation/`, `Jobs/`, `SemanticCaching/` |
| `src/EngineeringIntelligence.Application/Prompts/MeetingSummary/` | Shared system prompt, v1/v2 user templates, v3 structured system prompt |
| `src/EngineeringIntelligence.Application/Rag/` | RAG contracts, retrieval/context/prompt/orchestration implementations and options; ingestion pipeline remains a contract only |
| `src/EngineeringIntelligence.Application/Prompts/EngineeringKnowledge/v1/system.txt` | Semantic-cache generation prompt |
| `src/EngineeringIntelligence.Infrastructure/` | Concrete stores/providers/workers by feature; start at `ServiceRegistration.cs` to find active implementations |
| `src/EngineeringIntelligence.Infrastructure/SemanticCaching/Migrations/` | EF migration and model snapshot for response-cache tables only |
| `src/EngineeringIntelligence.Api/EvaluationData/` | Retrieval and semantic-cache evaluation JSON, copied on output/publish |
| `database/init/`, `database/migrations/` | Initial PostgreSQL schema and ordered manual changes |
| `database/benchmarks/` | Standalone vector index/recall/storage SQL and usage guide |
| `src/EngineeringIntelligence.Tests/` | xUnit unit/component tests, named by service/concern |
| `tests/EngineeringIntelligence.IntegrationTests/` | HTTP regression, PostgreSQL/Redis, lifecycle and optional live retrieval coverage |
| `docker-compose.yml`, `src/EngineeringIntelligence.Api/Dockerfile` | Local PostgreSQL/pgvector, Redis, pgAdmin, optional containerized API |
| `observability/grafana/` | Semantic-cache dashboard JSON and provisioning YAML |
| `postman/`, `scripts/` | Section collections/environments, seed and dashboard provisioning scripts |
| `docs/section-3.7/` through `docs/section-3.12/` (existing directories) | Detailed feature walkthroughs and operational examples; consult only the relevant section |

Most feature classes use the project namespace even when nested in folders. Search by class/interface name rather than assuming namespaces mirror directories. `ServiceRegistration.cs` exists in Core, Application, Bedrock and Infrastructure; API registration has its separate name above.
