Implement Module 4, Section 4.1 — RAG Architecture
and Fundamentals in the existing Engineering Intelligence
Platform.

Use the result of the previous solution inspection.

OBJECTIVE

Establish the application-level contracts and interfaces
for the future RAG ingestion and query pipelines.

IMPLEMENTATION

Add the following contracts unless equivalent types
already exist:

- RagRequest
- RagResponse
- RagSource
- RagEvidence
- RagRetrievalRequest
- RagContext
- RagPrompt
- RagIngestionRequest

Add the following interfaces unless equivalent
abstractions already exist:

- IRagOrchestrator
- IRagRetriever
- IRagContextBuilder
- IRagPromptBuilder
- IDocumentIngestionPipeline

Use the C# definitions supplied in Section 4.1.

ARCHITECTURE

- Follow the existing solution architecture.
- Place contracts in the appropriate application layer.
- Preserve the existing dependency direction.
- Follow current naming and coding conventions.
- Reuse existing provider-independent prompt types.
- Preserve the actual document and chunk identifier
  types where appropriate.
- Keep retrieval and reranking scores separate.
- Preserve document identity and source metadata.
- Keep application contracts independent of AWS SDK
  and PostgreSQL-specific implementation types.
- Preserve existing authorisation boundaries.

TESTING

Add contract-level automated tests covering:

- Default request values.
- Empty evidence.
- Evidence identity preservation.
- Empty response sources.
- Separation of retrieval and reranking scores.

Use the existing test framework.

RESTRICTIONS

Do not implement the RAG orchestration logic yet.
Do not create a RAG controller or API endpoint.
Do not introduce placeholder services that throw
NotImplementedException.
Do not register interfaces without implementations.
Do not implement document ingestion.
Do not implement chunking.
Do not introduce additional embedding services.
Do not duplicate hybrid search or reranking.
Do not modify database schemas.
Do not introduce new NuGet packages unless necessary.
Do not change existing endpoints or their behaviour.

VERIFICATION

Build the solution and run the automated tests.

Report:

- New files.
- Modified files.
- Existing components reused.
- Any differences from the proposed contracts and why.
- Build results.
- Test results.
- Existing retrieval response fields that cannot yet
  be mapped to RagEvidence.

Do not proceed to Section 4.2.