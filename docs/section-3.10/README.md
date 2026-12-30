# Section 3.10 — Retrieval evaluation and benchmarking

The existing API now evaluates document retrieval through four scoped adapters:
`semantic`, `keyword`, `hybrid`, and `reranked`. It reuses the current ingestion,
embedding, PostgreSQL, fusion, Bedrock reranking, tenant context, and OpenTelemetry
pipeline. No database migration or new AWS client is introduced.

## Run a benchmark

1. Apply the existing database initialization and migrations 003–005, as described
   in [the database guide](../../database/migrations/README.md). Start PostgreSQL
   and the Development API on port 5000 using the existing configuration.
2. Use the existing PostgreSQL documents for the trusted Development tenant.
   The inspected database contains `doc-001` through `doc-006`; no new documents,
   metadata changes, embedding updates or seeding are needed. Do not run the
   Section 3.7 seed script for this dataset: it describes a different corpus.
   Restart the API after updating the dataset allowlist in configuration.
3. Import [the Postman collection](../../postman/Section-3.10.postman_collection.json),
   whose `baseUrl` is `http://localhost:5000`. Run **Benchmark named versioned dataset**,
   or issue:

   ```powershell
   $request = @{
       datasetId = 'local-documents-v1'
       strategies = @('semantic', 'keyword', 'hybrid', 'reranked')
       topK = 3
   } | ConvertTo-Json
   $reports = Invoke-RestMethod 'http://localhost:5000/api/evaluation/retrieval/benchmark-dataset' `
       -Method Post -ContentType 'application/json' -Body $request
   $reports | Select-Object strategy, summary, qualityGates
   ```

The sample dataset contains **12** labelled questions grounded in the actual six
PostgreSQL documents: database connection pools (`doc-001`), CPU utilisation
(`doc-002`), expired authentication tokens (`doc-003`), database query timeouts
(`doc-004`), Kubernetes pod restarts (`doc-005`), and memory leaks (`doc-006`).
It includes exact terms, the JWT acronym, troubleshooting and multi-concept queries.
The versioned dataset `local-documents-v1` and root `retrieval-dataset.json` contain
identical questions and canonical lowercase labels. The latter remains a query array
for inline requests; the named file is a versioned dataset envelope.

There is no default metadata tag filter because all six inspected rows have `{}`
metadata. The existing trusted tenant filter still applies to every search. The
historical `section37-v1.json` file describes a separate, uninstalled corpus and is
no longer in the default allowlist; an obsolete identifier now returns 400 rather
than silently evaluating an empty tagged corpus. Label/corpus changes require a
new dataset version and invalidate incompatible baselines.

## Zero-score investigation and diagnostics

Read-only inspection of `vector_documents` found six `tenant-a` rows with lowercase
`doc-*` IDs and the content listed above. The original query array used uppercase
`DOC-*` labels, referenced nonexistent `DOC-007`/`DOC-008`/`DOC-009`, and asked about
ECS deployment, backups, logging and caching rather than the stored content. The
previous default named dataset referenced absent `section37-*` IDs and applied a
`section-3.7` tag filter that excluded every existing row. These are ground-truth
and corpus-selection errors, not metric-formula errors.

Reproduction against the running API: `connection pools` with `doc-001` produces
Recall/Hit/MRR/NDCG of 1; changing just the expected ID to `DOC-001` produces zero.
The old tagged named dataset returns no results for all its questions. With the
canonical label, a live `database connection pools` benchmark across all four
strategies ranked `doc-001` first and produced Precision@3 = 1/3 and the other four
metrics = 1. Identifier comparison remains ordinal and case-sensitive; no case
folding, trimming or aliasing was introduced.

Each per-query result exposes the question, ranked `retrievedDocumentIds`, positive
`expectedDocumentIds`, ranked `matchedDocumentIds`, `missingDocumentIds`, all input
`relevanceJudgments`, ranked `retrievedRelevanceGrades` (including zero for unlabelled
results), and `relevantResultCount`. These are response diagnostics, never metric
labels. Empty retrieval retains all missing expected IDs and judgments. Missing or
invalid judgments still fail validation. Legacy exact-code searches such as just
`HTTP 401` depend on indexed error-code metadata; this dataset uses content queries
such as `JWT access tokens` that work with the inspected empty metadata, without
changing normal keyword endpoint behavior.

Semantic candidate `DocumentId` is the stored result `Id`; keyword candidates use
the stored `Id` as both `ChunkId` and `DocumentId`; hybrid preserves both IDs and
reranking maps ranked chunk IDs back to their parent document IDs. All adapters
preserve canonical values. Parent-aware test cases additionally verify that chunk
IDs never accidentally become evaluation IDs.

## Endpoint contracts

All four routes are MVC controller actions under `/api/evaluation/retrieval` and
exist **only in Development**, including OpenAPI discovery. Production returns
404. They use the existing `ai-api` rate limiter and accept at most a 1 MiB body.
No client-supplied tenant ID is accepted by retrieval; `ITenantContext` remains
the authority. The optional metadata filters can narrow the trusted tenant's
results and are validated by the existing metadata implementation.

| POST suffix | Body | Response |
|---|---|---|
| `/metrics` | `{ topK, retrievedDocumentIds, relevantDocuments: [{ documentId, relevance }] }` | `RetrievalMetrics` |
| `/run` | `{ strategy, topK, queries, filters?, baseline? }` | `EvaluationReport` |
| `/benchmark` | `{ strategies, topK, queries, filters?, baselines? }` | Reports sorted by descending mean NDCG |
| `/benchmark-dataset` | `{ datasetId, strategies, topK, baselineId? }` | Versioned dataset reports sorted by NDCG |

Each query is `{ queryId, query, relevantDocuments }`. Query IDs must be unique;
question text is required and limited to 2000 characters. Label IDs must be unique
and grades must be 0–3, with at least one grade greater than zero. Missing label
IDs or grades are rejected. Unknown retrieved IDs are treated as grade zero.
Invalid requests and incompatible baselines return 400; provider/database failures
use the existing exception handling. Caller cancellation propagates. Timeouts
return the existing 504 response. Failed queries are never silently dropped.

Reports include each query's retrieved IDs, all positively labelled expected IDs,
missing expected IDs, metrics and retrieval latency. `evaluationUnit` is explicitly
`document`. Report metadata includes schema version, dataset ID/version for named
datasets, and a deterministic fingerprint of questions, grades and filters.
Quality gate results are returned as `{ passed, failures }`; a gate failure is
still HTTP 200 with a valid quality report, suitable for CI assertions.

## Ranking and metrics

Precision divides relevant hits by **K**, even for short result lists. Recall
divides by all positively labelled ground-truth documents. Hit is 0/1; reciprocal
rank is zero or the inverse rank of the first relevant result. NDCG uses
`(2^grade - 1) / log2(rank + 1)` with one-based ranks; its ideal ranking uses **all**
labels sorted by grade, truncated at K. Macro means are calculated over all queries.
P95 uses nearest rank: `ceil(0.95 * count) - 1` in the sorted latency list.

The calculator rejects duplicate retrieved IDs, including outside the cutoff.
Adapters first map ranked chunks to parent document IDs, retain each document's
highest-ranked occurrence, then apply K. Semantic and keyword adapters use the
existing bounded candidate methods; hybrid uses its existing request contract.
The reranked strategy retrieves hybrid candidates, calls `RerankingService`, maps
chunk IDs back to parent document IDs, then deduplicates before K. It reranks the
whole candidate pool so duplicate chunks cannot consume the document cutoff.

The inspected storage schema represents one document per row and uses the same ID
as chunk/document ID. Parent-aware candidate/result contracts already exist and
are exercised by deterministic tests. No new parent-ID column or chunking
algorithm is added. Candidate depth is bounded; fewer than K distinct documents
can legitimately be returned even if more documents exist beyond that pool.
The configured candidate depth is shared by all strategies for comparability.

Evaluation rejects partial hybrid results and reranker fallback. Normal search
endpoints retain their existing partial/fallback behavior; a failed retrieval
cannot become a misleading low score or an apparent Bedrock result in evaluation.
Queries and strategies execute sequentially against the same dataset and K.
The existing provider accounting, capacity and cost budgets remain in force.

## Configuration and quality gates

`RetrievalEvaluation` in `src/EngineeringIntelligence.Api/appsettings.json` defines:

| Setting | Default | Purpose |
|---|---:|---|
| `MaxTopK` | 20 | Maximum evaluation cutoff, compatible with hybrid's existing public limit |
| `MaxQueries` | 20 | Maximum queries per run/benchmark |
| `MaxStrategies` | 4 | Maximum submitted strategies, including duplicates |
| `CandidateCount` | 20 | Candidate pool per strategy; must be at least MaxTopK and at most 20 |
| `MaxRelevantDocuments` | 1000 | Label/result-list bound |
| `TimeoutSeconds` | 120 | Whole run/benchmark deadline; linked cancellation reaches retrieval |
| `MaxDatasetBytes` | 1048576 | Maximum size of dataset or baseline files |
| `DataDirectory` | `EvaluationData` | Administrator-configured root relative to API content root |

Datasets and baselines are independent allowlists mapping identifiers to JSON
**leaf filenames** in that directory. Requests cannot specify paths. Traversal,
absolute filenames, symbolic-link files, oversized files, and invalid JSON are
rejected. Missing/malformed configured files are configuration failures, not empty
datasets. The versioned sample JSON is copied into build/publish output.

Quality gates are bound from the top-level `RetrievalQualityGates` section:
recall ≥ 0.80, MRR ≥ 0.75, NDCG ≥ 0.80, P95 latency ≤ 500 ms,
and an absolute NDCG drop ≤ 0.03 when a baseline is supplied. Configure
`RetrievalQualityGates.MinimumRecall`, `MinimumMrr`, `MinimumNdcg`, `MaximumP95LatencyMs`,
and `MaximumNdcgRegression` for the workload. Startup validates bounds and finite
thresholds. Thresholds do not alter ranking.

## Versioned baselines

The Postman **Benchmark and capture inline baseline** request saves reports in a
collection variable. Run **Compare with captured inline baseline** with the same
inline dataset/K. Its tests assert that all quality gates pass.

For a named-dataset baseline, save a real benchmark result, never a fabricated score:

```powershell
# Use $reports from the named-dataset request above.
@{ schemaVersion = 1; reports = @($reports) } | ConvertTo-Json -Depth 30 |
    Set-Content 'src/EngineeringIntelligence.Api/EvaluationData/local-documents-baseline-v1.json'
```

Add `"local-documents-baseline-v1": "local-documents-baseline-v1.json"` to
`RetrievalEvaluation.Baselines`, restart the Development API, and submit the same
named-dataset request with `"baselineId": "local-documents-baseline-v1"`. An inline run
accepts `baseline`; an inline benchmark accepts `baselines`, one report per strategy.
Comparison requires identical report schema, evaluation unit, candidate depth, strategy, K, query
count, dataset fingerprint and named dataset ID/version. Incompatibility is
rejected before retrieval. Baseline NDCG regression is an **absolute** difference.
Version corpus contents when modifying existing documents, and retain the same tenant
and model configuration when measuring a regression. The evaluator
does not take a transactional snapshot of a changing corpus or verify model versions.

## Observability and verification

The existing `AI.Retrieval` source/meter is registered with the application's
OpenTelemetry exporter. `retrieval.evaluate` spans include strategy, query count,
K, aggregate quality and gate status. Metrics record evaluation duration/status,
query count and aggregate precision, recall, hit rate, MRR and NDCG. Labels contain
only registered strategy names and bounded status values; raw queries, content,
document IDs and dataset fingerprints are not metric labels. Failed/cancelled runs
record duration but do not emit invented quality metrics.

From the repository root:

```powershell
dotnet build EngineeringIntelligence.slnx
dotnet test EngineeringIntelligence.slnx --filter 'Category!=LiveBedrock'
```

If a running API locks the normal output directory, use
`-p:OutputPath="$((Get-Location).Path)/artifacts/section310/"` for build/test. Keep
the isolated output inside the repository because the existing dataset test locates
the solution by walking up from the test output directory.

Ordinary unit and HTTP integration tests use deterministic fake strategies/models,
exercise the real MVC host and configuration, and make no AWS calls. The PostgreSQL
regression test loads the six-document snapshot copied from the
inspected database into its own disposable schema and exercises real retrieval
services, SQL and MVC evaluation with deterministic provider doubles. Original rows
are not changed. PostgreSQL tests retain the existing
`VECTOR_DATABASE_TEST_CONNECTION` opt-in and isolated schema pattern. The live
Bedrock smoke test is separately opt-in:

```powershell
# Requires a running Development API, existing database and working existing AWS credentials.
$env:RUN_LIVE_RETRIEVAL_TESTS = '1'
dotnet test tests/EngineeringIntelligence.IntegrationTests --filter 'Category=LiveBedrock'
```

The live smoke test calls the running local API; the API owns all AWS clients and
authentication. It incurs embedding/reranking charges and still obeys existing
budgets. It is skipped by default. Postman examples also use real services.

Implementation files are grouped under AI.Core/Evaluation (contracts and pure
metrics), Application/Evaluation (adapters, validation, orchestration, quality gates),
Infrastructure/Evaluation (allowlisted file access), and the existing API controller,
configuration, observability registration and test projects.

## Embedding version comparisons (Section 3.11)

POST `/api/evaluation/retrieval/compare-versions` reuses these datasets, strategies
and metrics with explicitly pinned profiles. Reports and release gates are stored
against each index/corpus revision. See [Section 3.11](../section-3.11/README.md)
for migration, configuration, request bodies and activation requirements.
