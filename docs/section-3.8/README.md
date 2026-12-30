# Section 3.8 — Hybrid Search and Reciprocal Rank Fusion

POST **http://localhost:5000/api/search/hybrid** runs the existing semantic and keyword
application services concurrently, then fuses their ordered candidates using weighted
Reciprocal Rank Fusion. Keyword search remains POST /api/search/keyword; standalone
semantic search remains POST /api/semantic-search/search. SearchController now owns
both keyword and hybrid actions. All previous URLs and standalone response contracts
are retained. There is no new database, SQL copy, embedding model, package, reranker
or RAG answer-generation step. No schema migration is required beyond existing 003–005.

## Architecture

```mermaid
flowchart TD
    API[SearchController] --> H[HybridSearchService]
    H --> S[ISemanticRetriever adapter]
    H --> K[IKeywordRetriever adapter]
    S --> AS[Existing ISemanticSearchService]
    K --> AK[Existing IKeywordSearchService]
    AS --> E[Existing IEmbeddingService / Titan]
    AS --> V[Existing IVectorStore / pgvector SQL]
    AK --> KS[IKeywordSearchStore / existing full-text SQL]
    H --> R[IRankFusionService / pure RRF]
```

SearchCandidate and retriever contracts live in AI.Core. Hybrid options, validation,
contracts, orchestration and pure ranking live in Application. Infrastructure adapters
wrap existing application services and classify expected provider/database failures.
The former keyword SQL abstraction is now IKeywordSearchStore, distinguishing its
database role from the IKeywordRetriever hybrid adapter. Existing KeywordSearchService
and PostgresKeywordRetriever are reused; no self-HTTP calls are made.

The NpgsqlDataSource stays singleton. Retrievers, application services, vector stores
and tenant context are scoped; pure IRankFusionService is singleton. Each SQL operation
leases its own connection. Parallel branches never share a command/reader/transaction.
The scoped DevelopmentTenantContext snapshots its trusted tenant on first use so
parallel branches cannot mix tenants during a configuration reload. The lab resolver
still refuses use outside Development; production needs an authenticated tenant resolver.
Tenant/body filter overrides remain rejected. Every SQL candidate is filtered by the
same trusted tenant and MetadataFilter before ranking/LIMIT.

## Candidate depth and preserved public limits

Hybrid public TopK defaults to **5** and accepts **1–20**. The requested candidate
budget per branch is min(TopK * CandidateMultiplier, MaxCandidates), default 20 for
TopK=5, and never exceeds **100**. Internal candidate methods share the same private
service/query paths, including keyword identifier matching and semantic embedding
generation, but have their own bounded 1–100 retrieval depth. They do not widen the
public semantic limit (default 50) or keyword configured limit (default 100).

No embedding is generated for filters or for keyword retrieval. Semantic retrieval
performs one logical embedding call, followed by the existing pgvector query. Existing
provider retry policies can still make physical attempts; the hybrid workflow itself
is never automatically retried. Internal semantic retrieval avoids the standalone
response's extra document-count query. There is no duplicate embedding generation.

Current document/chunk IDs are strings, including section37-* IDs. SearchCandidate,
HybridSearchResult and deduplication use these actual IDs rather than GUIDs. As in
Section 3.7, each persisted row is one retrieval unit, so chunkId and documentId are
the same existing row ID until a real chunking model is introduced. Filters reuse
MetadataFilter rather than introducing a second SearchFilters type.

## RRF behavior

Ranking trusts each retriever's returned order. It does not sort/combine their raw
score magnitudes. After first-occurrence deduplication within each branch, ranks are
one-based. For a candidate present in a branch:

```text
semantic contribution = SemanticWeight / (RrfK + semantic rank)
keyword contribution  = KeywordWeight  / (RrfK + keyword rank)
fusion score          = semantic contribution + keyword contribution
```

A missing branch rank contributes zero. The default RrfK is 60 and both weights are
1. Scores are sorted descending, then chunkId with ordinal string comparison for
deterministic ties. The semantic candidate supplies content when both branches return
the same chunk. Original cosine/lexical scores are retained only for optional diagnostics;
they are not normalized or added. Fusion scores are neither cosine similarity nor
probabilities. No second LLM or reranking pass is used.

## Configuration

```json
"HybridSearch": {
  "RrfK": 60,
  "CandidateMultiplier": 4,
  "MaxCandidates": 100,
  "SemanticWeight": 1.0,
  "KeywordWeight": 1.0,
  "EnablePartialResults": true,
  "BranchTimeoutSeconds": 10
}
```

Options use startup validation: RrfK > 0, multiplier 1–100, MaxCandidates 20–100,
finite positive weights and branch timeout 1–120 seconds. The MaxCandidates ceiling
is 100 per Section 3.8, even though an earlier draft snippet allowed 1000.
Environment overrides use names such as HybridSearch__EnablePartialResults and
HybridSearch__BranchTimeoutSeconds. Restart the API after changing configuration.

## Failures, cancellation and partial responses

Task.WhenAll runs both branches. Each gets its own linked cancellation source and
deadline. Existing Bedrock/Npgsql operations honor that token; work is not abandoned
on background tasks when a response completes. Deadlines are cooperative cancellation,
not a mechanism for detaching an implementation that ignores its token.

Only expected infrastructure failures are normalized as RetrievalUnavailableException:
transient transport/database resource/shutdown failures, upstream unavailability or
throttling, model/circuit timeouts, invalid upstream output and capacity exhaustion.
Provider validation/access-denied errors, database permission errors, SQL/programming
errors, metadata validation, budget-policy failures and caller cancellation propagate
through the existing handlers. In particular, a missing migration is not disguised
as a healthy partial response. Logs contain safe type names, never exception payloads.

| Situation | Result |
|---|---|
| Both branches healthy | 200, isPartial=false, empty failedRetrievers |
| Both healthy but no matching candidates | 200, empty results, isPartial=false |
| One expected branch failure, partial enabled | 200, isPartial=true, surviving branch fused alone |
| One expected failure, partial disabled | 503 trace-aware ProblemDetails |
| Both expected failures | 503 trace-aware ProblemDetails |
| A branch deadline expires | Same failure policy as above |
| Caller cancellation | Propagated; never converted to a partial success |
| Invalid query/TopK/filter/body tenant | 400 before retrieval/embedding |
| Validation/authorization/programming failure inside retrieval | Propagated with existing error translation, never degraded |

FailedRetrievers contains only stable names semantic/keyword, not internal messages.
When included, diagnostics show requested CandidateK; actual branch counts; unique
and overlapping ID counts; per-branch, fusion and total milliseconds; and per-result
ranks, original scores and contributions. Returned counts may be less than the budget
due to filters, available data or approximate vector recall. Diagnostics are null by
default, both globally and per result.

## Postman

Start the existing Development API on port 5000. Seed Section 3.7 through the existing
development script if desired; initial/forced seeding and live hybrid requests invoke
Bedrock and incur normal usage. Automated tests use fake embeddings, not AWS.

POST http://localhost:5000/api/search/hybrid with Content-Type application/json:

```json
{
  "query": "payment timeout",
  "topK": 5,
  "filters": { "service": "payment-service", "environment": "production" },
  "includeDiagnostics": true
}
```

Inspect results[].fusionScore, diagnostics.semanticRank/keywordRank, original scores,
individual contributions, candidate/overlap counts and durations. Repeat with
includeDiagnostics=false to see the default minimal result shape. TopK=20 requests
80 internal candidates with default settings; TopK=21 returns 400. A valid filter
with no matching documents returns a healthy empty collection. The exact error-code
query E-PAY-042 still uses structured matching in the keyword branch, while the semantic
branch may retrieve related documents: hybrid is not an exact-only endpoint.

Import postman/Section-3.8.postman_collection.json; it can reuse the Section 3.7 baseUrl
environment. Current lab auth is noauth with server-controlled tenant context. Normal,
diagnostic, filtered, empty, max-limit and invalid/access-override scenarios are provided.
Controlled-outage requests cover semantic/keyword failures, timeout, both failures and
partial-disabled 503. Run that folder selectively against a deliberately controlled
development setup; the requests themselves do not inject faults. Automated tests
exercise failure policies without changing live credentials or disabling databases.
Use Postman's Cancel for caller cancellation; an aborted request need not return JSON.

## OpenTelemetry

### Checking whether keyword retrieval contributed

Calling the embedding service during a hybrid request is expected: the semantic
branch always needs a query vector. It does not mean the keyword branch was skipped.
Send `includeDiagnostics: true` and inspect:

- `diagnostics.keywordCandidates`: matches returned by keyword retrieval before fusion.
- `results[].diagnostics.keywordRank` and `keywordContribution`: whether a returned
  result received a keyword contribution. A null rank and zero contribution mean it did not.
- `isPartial` and `failedRetrievers`: a failed/timed-out keyword branch reports
  `isPartial: true` and includes `keyword`. Zero matches alone are a successful search.

Compare `POST /api/search/keyword` with the same query and filters. Full-text matching
uses AND between unquoted terms by default; it is not semantic matching. For example,
`payment timeout` requires both English lexemes in document content, whereas
`payment OR timeout` accepts either. Metadata and tenant predicates can also remove
matches. `timeout` and `time out` are different lexical inputs: stemming does not
join separate words or supply synonyms. Compare the same exact query and filters
through both endpoints when checking candidate counts.
Keyword indexing currently covers content, not titles. An exact recognized
error-code query uses the existing structured errorCodes metadata.

If the Section 3.7 payment examples return zero matches, ensure the example documents
were actually ingested. The repeatable development script is
`powershell -File scripts/Seed-Section37.ps1`; it calls the existing embedding service
for new documents and therefore incurs normal Bedrock charges. It is not run by tests
or automatically during troubleshooting.

Existing structured logs show `Keyword search completed` with ResultCount and the
hybrid completion log shows KeywordCount. The `search.hybrid.keyword` and
`ai.keyword.retrieve.postgresql` spans distinguish a real keyword query from the
semantic provider call. Fusion can return the same IDs as semantic search while
changing their scores/order; overlap is not evidence that keyword retrieval was skipped.

The existing EngineeringIntelligence.AI source/meter and OTLP localhost:4318 exporter
are reused. Required spans are exactly search.hybrid, search.hybrid.semantic,
search.hybrid.keyword and search.hybrid.fusion. Existing semantic/keyword/provider
child spans remain. Numeric topK, candidate budget, filter count, result count and
partial flag are trace fields; raw queries, content, embeddings and tenant IDs are not.

| Instrument | Type / scope |
|---|---|
| ai.hybrid.search.duration | Histogram seconds, valid hybrid execution including failures/cancellation |
| ai.hybrid.search.retrieval.failures | Counter, expected branch failures/timeouts only |
| ai.hybrid.search.partial.responses | Counter, successful partial responses |
| ai.hybrid.search.candidates | Histogram, actual candidate count per retriever on successful/partial responses |
| ai.hybrid.search.overlapping.candidates | Histogram, overlap per successful/partial response |

Metric labels are fixed status/retriever/reason values only. Discover
`{__name__=~".*ai_hybrid_search.*"}` in Grafana's existing Prometheus source; typical
duration histogram names end in _seconds_bucket. Find the four spans in Tempo and
correlate safe structured completion/failure logs in Loki. Live collector/UI delivery
is a separate manual check; metric/activity emission is listener-tested.

## Verification and files

Use the normal solution build/test commands. Set VECTOR_DATABASE_TEST_CONNECTION
securely to enable isolated-schema PostgreSQL tests. Existing 003–005 migrations and
pgvector are prerequisites; no new schema objects are introduced for hybrid search.
Tests cover RRF ranks/weights/duplicates/ties, independent task starts, candidate caps,
configuration rejection, partial/503 policy, cooperative timeout, caller cancellation,
unexpected/authorization propagation, safe spans/metrics and legacy endpoints.

Real PostgreSQL endpoint tests use deterministic fake embeddings and verify metadata
and tenant isolation, one logical embedding call, partial responses, strict 503 and
propagated provider access denial. A depth test retrieves 60 candidates despite a
public semantic cap of 50 and keyword cap of 5. A concurrency test blocks both reads
and observes two distinct waiting PostgreSQL backend PIDs before releasing them.
All test schemas are GUID-named and cleaned up. No automated test calls Bedrock.

New files are under AI.Core/HybridSearch, Application/HybridSearch and
Infrastructure/HybridSearch, plus hybrid unit/HTTP/PostgreSQL tests, this guide and
the Postman collection. Modified files include the keyword SQL abstraction, internal
candidate methods in the existing services/stores, VectorSearchOptions, scoped tenant
snapshot, DI/configuration/error mapping, route tests and shared SearchController
(renamed from KeywordSearchController with the keyword URL unchanged).

Live Bedrock quality/cost comparisons, Postman UI execution, live Grafana delivery
and production authenticated tenant resolution are not established by deterministic
automated tests. No reranking or RAG answers are implemented.
