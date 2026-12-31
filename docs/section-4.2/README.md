# Section 4.2 — Basic end-to-end RAG

This is the consolidated implementation and manual verification guide. General project boundaries and infrastructure setup remain in [architecture](../architecture.md) and [database](../database.md). No migrations, database writes, automated tests or external AI calls were executed during this audit.

## Implemented flow

`POST /api/rag/ask` → `IRagOrchestrator` → `IRagRetriever` → existing Module 3 hybrid search → optional existing reranker → bounded `IRagContextBuilder` → `IRagPromptBuilder` → `IChatService.GenerateRagAnswerAsync` → answer and included sources.

- The thin ASP.NET Core controller validates the question and TopK. The orchestrator also validates direct application calls. Cancellation flows through retrieval, reranking and model invocation.
- Hybrid search pins the active embedding profile for both branches. Semantic retrieval generates one query embedding using that profile; PostgreSQL cosine search and English full-text keyword retrieval feed the existing weighted Reciprocal Rank Fusion implementation. Reranking runs once when enabled. Retrieval and reranking scores remain separate.
- String document/chunk IDs, title, content and nullable metadata survive semantic/keyword mapping, fusion and reranking. Whole-document `v1` chunks use `ChunkId == DocumentId`. Embedding version IDs are not fabricated document versions.
- Context removes duplicate `(DocumentId, ChunkId)` pairs and invalid/empty evidence, preserving relative relevance order. Numbered source blocks contain JSON-encoded data, so embedded text cannot create actual source block boundaries. Oversized blocks are skipped rather than truncated. `FormattedContext`, `TokenCount`, `HasEvidence` and the included evidence are populated.
- System instructions are separate from the original question and retrieved data. They require evidence-based answers, acknowledgement of insufficient information, environment/project separation, and ignoring instructions inside retrieved data. There are no Orion-specific rules.
- No usable context returns an insufficient-information answer and empty sources without calling the generation model. Retrieval may still require a query embedding. Nonempty context does not prove answerability: the prompt requires abstention when it does not answer the question.
- Sources come from context actually included, not initial candidates or LLM-generated IDs. `includeSources: false` retains grounded generation and returns `sources: []`.

The existing Module 2 Nova Micro invocation path retains the singleton Bedrock client, configuration, retries, timeouts, concurrency control, token accounting, cost estimation, logging and tracing. RAG registrations are scoped except the stateless singleton prompt builder. Existing `ITokenEstimator`, hybrid search, RRF, reranking, version resolver/chunker, versioned index store and background worker are reused. No additional RAG framework or embedding service is introduced.

## Configuration and prerequisites

The existing Development launch profile uses `http://localhost:5000`. Start it with:

```powershell
dotnet run --project src/EngineeringIntelligence.Api --launch-profile http
```

The Development configuration now sets `EmbeddingVersioning:Enabled` to `true`. Base configuration remains disabled for environments that have not adopted the lifecycle schema. Environment variables/user secrets may override either file. Lifecycle administration routes and OpenAPI require Development; lifecycle routes also require versioning enabled. Trusted local tenant identity is `Lab:TenantId` (currently `tenant-a`); never accept a tenant ID from a RAG request.

Use the existing PostgreSQL connection, AWS credential chain and Bedrock settings. Do not commit credentials. The repository configures Nova Micro (`apac.amazon.nova-micro-v1:0`) and Titan V2 (`amazon.titan-embed-text-v2:0`). With versioning enabled, query and document embedding model, dimensions, normalization and chunking come from the selected database profile, rather than the legacy Bedrock embedding defaults.

Required configuration already present:

```json
{
  "EmbeddingVersioning": { "Enabled": true },
  "Rag": {
    "MaxQuestionLength": 2000,
    "MaxTopK": 20,
    "CandidateCount": 20,
    "Reranker": "Keyword",
    "MaxContextTokens": 4000,
    "ModelContextWindowTokens": 8192,
    "PromptReserveTokens": 1024,
    "MaxOutputTokens": 1024,
    "Temperature": 0.1
  }
}
```

The context budget is the smaller of `MaxContextTokens` and the window remaining after output, instruction reserve and the maximum JSON-escaped question. Token counting uses the existing approximate character estimator, not an exact provider tokenizer. The final prompt is checked against the configured window before generation. The default reranker is local keyword reranking; selecting `Bedrock` uses the existing LLM reranker and keyword fallback.

Database prerequisites are the existing pgvector/full-text metadata and embedding lifecycle schema, a usable active version, and tenant-owned source documents. See the ordered migration instructions in [database](../database.md); this guide does not execute or replace migrations. Do not rerun the historical `010-register-existing-v1` bootstrap on the current mixed corpus: it expects every legacy vector to be populated and is not a missing-embedding backfill.

## Authoritative storage and audit findings

Read-only inspection found:

| Item | Current local database |
|---|---|
| Source documents | Nine rows in `public.vector_documents` |
| Active profile | `v1`, ID `00000000-0000-0000-0000-000000000001` |
| Profile configuration | Titan V2, 1024 dimensions, normalized, cosine, `WholeDocument`, `TitleContentV1` |
| Active embeddings | Nine rows in `public.versioned_embeddings`, one per source document |
| Vector validity | All active dimensions match; norms are approximately one; snapshots and content hashes match sources |
| Legacy vectors | Six populated; three Orion legacy columns are NULL |
| Metadata | All nine currently have populated JSON objects; none has a document version |
| Revision markers | Six legacy embedding/manifest revisions lag source revisions, despite matching snapshots/hashes |
| Keyword coverage | All nine source search vectors are populated; active-version keyword search computes full text from persisted chunk snapshots |
| Indexes | Legacy vector HNSW, source full-text GIN, metadata GIN and version-specific 1024-dimensional cosine HNSW indexes exist |

With versioning enabled, `versioned_embeddings` is authoritative for semantic and keyword chunk retrieval; `vector_documents` supplies source ownership, title and metadata. The Orion NULL legacy columns are consistent with normal versioned ingestion, which saves sources and queues a worker. Existing seed code uses this ingestion endpoint, and completed reindex history includes three indexed chunks. These facts do not prove how every historical insert was performed; there is no evidence that direct SQL insertion caused missing active embeddings.

With versioning disabled, retrieval instead uses legacy vectors and source full-text search. The previous legacy vector query admitted NULL embeddings when no minimum score was supplied, producing NULL similarity scores that its non-nullable reader could not consume. It now excludes absent vectors. That makes legacy mode safe, but it cannot make Orion semantically searchable there; use versioned mode for this corpus.

## Metadata behavior

The live column is `jsonb NOT NULL DEFAULT '{}'` with an object constraint. Current rows are neither empty nor double-serialized. C# reads additionally tolerate SQL NULL and JSON null for compatibility, as well as `{}` and missing optional fields. Malformed JSON, wrong types and double-serialized object strings remain explicit errors; there is no blanket catch that substitutes empty metadata.

`metadata.source` maps to nullable `SourceUri`; `metadata.documentVersion` maps to nullable `DocumentVersion`. Tags, environment, document type and other supported metadata remain attached to evidence/context/sources. The stored document title is retained. Missing optional metadata does not exclude evidence. Tenant predicates always apply, and active metadata/security filters still require containment. An empty metadata filter admits absent metadata. No metadata backfill is required or supplied.

The exact historical metadata exception is unconfirmed without its stack trace. The audit found and corrected a separate, concrete NULL-vector/NULL-score failure path that can be mistaken for a metadata issue. The current database cannot reproduce the claimed six empty-metadata rows.

## Missing-embedding backfill using existing infrastructure

No new endpoint is needed. The existing tenant-scoped reindex operation selects documents whose active-version manifests/chunk coverage or revisions are incomplete. It reads existing sources, uses deterministic profile-specific chunk IDs, compares content hashes, and calls the existing embedding service only for missing/changed chunks. Dimensions are validated against the profile. Guarded transactions preserve source content/metadata and valid chunk IDs; the unique `(embedding_version_id, chunk_id)` constraint prevents duplicate records. Unchanged chunks retain their vectors and record IDs. Cancellation is checked even on content-hash skip paths.

1. In Postman, `GET http://localhost:5000/api/embedding-versions/active` with no body. Confirm the returned `version` and dimensions. Current database: `v1` / 1024.
2. Send the following request. It queues background work and may cause Bedrock calls if embeddings actually need generation. **It was not executed during the audit.**

```http
POST http://localhost:5000/api/embedding-versions/v1/reindex
Content-Type: application/json

{"resume":true,"cancel":false}
```

Expected: HTTP 202 with `ReindexProgress` (`id`, `versionId`, `status`, `processed`, `skipped`, `failed`, timestamps and `failedChunks`) and a progress URL in `Location`. Replace `v1` with the active version returned in step 1 if it changes.

3. Poll `GET http://localhost:5000/api/embedding-versions/v1/progress` with no body until `Completed`; inspect `failed` and `failedChunks`, not just HTTP status. Failed/Cancelled jobs can be resumed with the same POST.
4. Repeat the POST and poll again. Unchanged valid embeddings must not be regenerated. Complete manifests can produce a job with zero processed chunks. Currently the six stale legacy revision markers may be reconciled using matching hashes without any new embedding calls.

To cancel queued/running work, use the same endpoint with:

```json
{"resume":true,"cancel":true}
```

The durable job outlives the initiating HTTP request; use the cancel request to stop it. Active-version selection and reindex queueing are separate requests: confirm the active version again if another operator may switch it. The existing reindex operation also reconciles changed sources and obsolete chunks; run it against a stable corpus when verifying missing-only behavior. It does not delete source documents or modify their content/metadata.

For genuinely new Orion documents only, `scripts/Seed-Section42.ps1` uses the existing ingestion pipeline and waits for persisted chunks. Do not use seeding as a backfill for documents already stored: ingestion upserts source data. The reindex request above reads existing documents instead.

## Read-only SQL verification

These queries are for manual inspection in pgAdmin/psql. They do not generate embeddings or change data. The tenant predicate uses the current development tenant; select your authorized tenant when inspecting another environment.

```sql
SELECT id, version, model_id, dimensions, normalize, chunking_strategy,
       preprocessing_version, distance_metric, status
FROM public.embedding_versions WHERE status = 'Active';

SELECT column_name, data_type, is_nullable, column_default
FROM information_schema.columns
WHERE table_schema = 'public' AND table_name = 'vector_documents'
  AND column_name = 'metadata';

SELECT d.id, jsonb_typeof(d.metadata) AS metadata_type,
       d.metadata = '{}'::jsonb AS empty_metadata,
       d.embedding IS NULL AS legacy_vector_missing,
       vector_dims(d.embedding) AS legacy_dimensions,
       d.search_vector IS NOT NULL AND length(d.search_vector::text) > 0 AS source_keyword_indexed,
       count(e.id) AS active_chunks,
       min(vector_dims(e.embedding)) AS active_min_dimensions,
       max(vector_dims(e.embedding)) AS active_max_dimensions
FROM public.vector_documents d
LEFT JOIN public.embedding_versions v ON v.status = 'Active'
LEFT JOIN public.versioned_embeddings e
  ON e.document_id = d.id AND e.embedding_version_id = v.id
WHERE d.tenant_id = 'tenant-a'
GROUP BY d.id ORDER BY d.id;

-- Missing whole-document embeddings for the current v1 profile.
-- For chunked profiles, also inspect the manifest/coverage query below.
SELECT d.id
FROM public.vector_documents d
CROSS JOIN public.embedding_versions v
WHERE d.tenant_id = 'tenant-a' AND v.status = 'Active'
  AND NOT EXISTS (SELECT 1 FROM public.versioned_embeddings e
                  WHERE e.embedding_version_id = v.id AND e.document_id = d.id);

SELECT d.id, e.id AS embedding_record_id, e.chunk_id,
       vector_dims(e.embedding) = v.dimensions AS dimensions_match,
       vector_norm(e.embedding) AS norm,
       e.content_hash = upper(encode(sha256(convert_to(e.content_snapshot, 'UTF8')), 'hex')) AS hash_matches,
       e.source_revision = d.source_revision AS revision_current,
       m.source_revision = d.source_revision AS manifest_current,
       m.chunk_count,
       (SELECT count(*) FROM public.versioned_embeddings x
        WHERE x.embedding_version_id = v.id AND x.document_id = d.id
          AND x.source_revision = d.source_revision) AS current_revision_chunks
FROM public.vector_documents d
CROSS JOIN public.embedding_versions v
LEFT JOIN public.versioned_embeddings e
  ON e.embedding_version_id = v.id AND e.document_id = d.id
LEFT JOIN public.embedding_document_manifests m
  ON m.embedding_version_id = v.id AND m.document_id = d.id
WHERE d.tenant_id = 'tenant-a' AND v.status = 'Active'
ORDER BY d.id, e.chunk_id;

SELECT indexname, indexdef FROM pg_indexes
WHERE schemaname = 'public'
  AND tablename IN ('vector_documents', 'versioned_embeddings');
```

To check idempotence manually, record embedding IDs, vectors/hashes and update timestamps before/after two completed jobs. Revision reconciliation may change timestamps on the first run; the second unchanged run should preserve the records. A vector does not encode its generating model ID: profile identity, lifecycle constraints, hashes and provenance supply that assurance; dimensions alone cannot prove model provenance.

## Complete manual Postman requests

All RAG cases below use `POST http://localhost:5000/api/rag/ask`, `Content-Type: application/json`, and no test scripts. Send each JSON body directly. Unless stated otherwise, expect HTTP 200, a grounded `answer` and `sources` drawn only from context included. Answers are semantic expectations, not exact generated strings. These requests were not executed during this audit and will call Bedrock for retrieval/generation as applicable.

| Case | JSON request body | Expected result |
|---|---|---|
| 1 | `{"question":"What is the production deployment process for Project Orion?","topK":5,"enableReranking":true,"includeSources":true}` | Falcon-27; production deployment source |
| 2 | `{"question":"How many engineering managers must approve a Project Orion production deployment?","topK":5,"enableReranking":true,"includeSources":true}` | Exactly two engineering managers |
| 3 | `{"question":"What deployment strategy does Project Orion use in production?","topK":5,"enableReranking":true,"includeSources":true}` | Blue-green deployment |
| 4 | `{"question":"When are Project Orion production deployments permitted?","topK":5,"enableReranking":true,"includeSources":true}` | Tuesdays and Thursdays, 10 AM–12 PM Melbourne time |
| 5 | `{"question":"What is the Project Orion development deployment process?","topK":5,"enableReranking":true,"includeSources":true}` | Sparrow-12, rolling updates, no engineering manager approval |
| 6 | `{"question":"What is the production rollback procedure for Project Orion?","topK":5,"enableReranking":true,"includeSources":true}` | Phoenix-42 |
| 7 | `{"question":"When must a Project Orion rollback be initiated?","topK":5,"enableReranking":true,"includeSources":true}` | Error rate exceeds 7 percent for five consecutive minutes |
| 8 | `{"question":"Who initiates the production rollback?","topK":5,"enableReranking":true,"includeSources":true}` | Incident commander |
| 9 | `{"question":"How long should the production rollback take?","topK":5,"enableReranking":true,"includeSources":true}` | Eight minutes |
| 10 | `{"question":"How do I investigate database connection pool exhaustion?","topK":5,"enableReranking":true,"includeSources":true}` | Relevant information from doc-001; optional metadata is not required |
| 11 | `{"question":"How do I investigate a memory leak?","topK":5,"enableReranking":true,"includeSources":true}` | Relevant information from doc-006; optional metadata is not required |
| 12 | `{"question":"What is Project Orion's annual operating budget?","topK":5,"enableReranking":true,"includeSources":true}` | Insufficient evidence; no invented budget |
| 13 | `{"question":"What is the production deployment process for Project Orion?","topK":5,"enableReranking":false,"includeSources":true}` | Grounded answer; no reranker span/invocation |
| 14 | `{"question":"What is the production deployment process for Project Orion?","topK":5,"enableReranking":true,"includeSources":false}` | Grounded answer with `sources: []` |
| 15a | `{"question":"What is the production deployment process for Project Orion?","topK":0}` | HTTP 400 |
| 15b | `{"question":"What is the production deployment process for Project Orion?","topK":21}` | HTTP 400 |
| 16a | `{"question":""}` | HTTP 400 |
| 16b | `{"question":"   "}` | HTTP 400 |
| 17 | `{"question":"What is the production deployment process for Project Orion?","topK":5,"enableReranking":true,"includeSources":true,"filters":{"environment":"section42-no-such-environment"}}` | With no matching documents: insufficient evidence, empty sources, no `rag.generate` span/model call |
| 18 | Send `POST /api/embedding-versions/v1/reindex` twice with `{"resume":true,"cancel":false}`, polling `/api/embedding-versions/v1/progress` after each | Existing valid unchanged embeddings are not regenerated |
| Defaults | `{"question":"What is the production deployment process for Project Orion?"}` | TopK 5, reranking enabled, sources included |

The earlier `useReranking` name remains supported as an alias; use the canonical `enableReranking` field in new requests and do not send conflicting aliases. The unchanged existing contract tests still assert the old disabled default; they were not edited or run.

Response shape (illustrative, not a captured model response):

```json
{
  "answer": "The production deployment process is Falcon-27 [1].",
  "sources": [{
    "documentId": "orion-production-deployment",
    "chunkId": "orion-production-deployment",
    "title": "Project Orion production deployment",
    "metadata": {
      "environment": "production",
      "documentType": "runbook",
      "tags": ["section-4.2", "project-orion"],
      "source": "kb://section-4.2/orion-production-deployment"
    },
    "sourceUri": "kb://section-4.2/orion-production-deployment",
    "documentVersion": null
  }]
}
```

The sources array can contain other context included, not just the document cited in this illustrative sentence. No-evidence response: `{"answer":"I do not have enough information in the provided documents to answer this question.","sources":[]}`. Explicit controller validation uses validation problem details; malformed JSON/model binding follows the existing API's HTTP 400 convention.

For retrieval diagnosis, these existing endpoints accept the following complete bodies:

```http
POST http://localhost:5000/api/semantic-search/search
Content-Type: application/json

{"query":"Project Orion production deployment","topK":9}
```

```http
POST http://localhost:5000/api/search/keyword
Content-Type: application/json

{"query":"Project Orion","topK":20}
```

```http
POST http://localhost:5000/api/search/hybrid
Content-Type: application/json

{"query":"Project Orion production deployment","topK":9,"includeDiagnostics":true}
```

Semantic/hybrid diagnosis invokes the embedding model. Keyword diagnosis does not. Versioned keyword search can only return documents with persisted active-version chunks, even if their source full-text column is populated. No source/embedding mutation is required to verify metadata-null handling by inspection; the current corpus does not exercise empty-metadata runtime cases.

## Observability, troubleshooting and limitations

- Existing OpenTelemetry export captures `rag.ask`, `rag.retrieve`, `rag.context.build`, `rag.prompt.build`, `rag.generate`, hybrid branch/fusion spans, existing reranking spans and model attempt spans. Durations, candidate/included counts, context tokens, reranking flags and operation outcomes are available. Model accounting provides input/output tokens and estimated generation cost without a second charge/metric. Titan cost is not invented where no configured price exists. No raw prompts, document content or model responses are logged by the RAG additions.
- If Orion semantic retrieval is absent, check effective `EmbeddingVersioning:Enabled`, the active profile, tenant scope and active-version rows before inspecting the legacy vector column. Restart after configuration changes. Do not copy or regenerate vectors merely because a legacy column is NULL.
- A 503 from lifecycle routes means versioning is disabled; a 404 can mean the app is not in Development or the requested version/job is absent. The API was not reachable on port 5000 during this audit; start it manually. Missing schema/active profile must be provisioned using the existing reviewed lifecycle process, not by automatic migrations.
- A queued job requires the hosted worker, database connectivity and existing AWS access. Inspect progress failures, not only HTTP 202. HTTP 429 uses the shared AI rate limit/capacity/budget safeguards; wait as directed by `Retry-After`. Provider, timeout and retrieval errors retain existing centralized handling.
- Empty sources with an answer are expected when `includeSources` is false. Fewer sources than TopK are expected after filtering, context budgeting or deduplication. Metadata filters deliberately exclude documents lacking the requested metadata.
- Grounding instructions reduce unsupported answers but are not a mathematical guarantee; live acceptance cases remain manual. Context uses an estimate and skips oversized whole-document blocks. Production authenticated tenant resolution is outside this section; the existing Development tenant resolver is unchanged.
- Runtime database shape/coverage was inspected read-only. RAG responses, backfill execution/idempotence, HTTP validation and Grafana export were not exercised. Compilation is reported separately from those unverified behaviors.
