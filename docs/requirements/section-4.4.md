Implement Module 4, Section 4.4 — Document Ingestion
Architecture in the existing Engineering Intelligence
Platform.

Before making changes:

1. Inspect the existing solution structure, application
   services, persistence layer, database migrations,
   dependency injection and testing conventions.

2. Locate the existing RagIngestionRequest and
   IDocumentIngestionPipeline created in Section 4.1.

3. Reuse those contracts. Do not introduce duplicate
   ingestion pipeline interfaces.

4. Inspect existing document ingestion functionality
   from Module 3 and reuse compatible components.

Implementation requirements:

- Implement the document upload endpoint.
- Support TXT, Markdown, PDF and DOCX uploads.
- Enforce a maximum file size of 10 MB.
- Calculate SHA-256 content hashes.
- Store original document bytes in PostgreSQL.
- Create persistent ingestion jobs.
- Make source storage and job creation transactional.
- Enforce uniqueness on document ID and document version.
- Implement duplicate request detection.
- Return HTTP 409 for conflicting document versions.
- Implement GET endpoints for individual and recent jobs.
- Implement PostgreSQL-backed background processing.
- Use atomic job claiming with FOR UPDATE SKIP LOCKED.
- Implement worker leases and expired lease recovery.
- Prevent stale workers from updating reclaimed jobs.
- Implement source integrity validation.
- Transition valid documents to ReadyForParsing.
- Add structured logging.

Architecture requirements:

- Preserve the existing project architecture.
- Use ASP.NET Core controllers.
- Keep persistence implementation in Infrastructure.
- Keep application logic independent of HTTP types.
- Reuse existing PostgreSQL configuration.
- Follow existing migration conventions.
- Reuse existing authentication and authorisation.
- Preserve existing document identifier types.
- Do not convert existing text document IDs to UUIDs.
- Do not remove or regenerate existing embeddings.

Scope restrictions:

- Do not implement document parsing.
- Do not implement text extraction.
- Do not implement chunking.
- Do not generate embeddings.
- Do not modify vector indexes.
- Do not call Bedrock.
- Do not modify existing RAG query behaviour.
- Do not introduce S3, SQS or additional infrastructure.
- Do not implement future curriculum sections.

Testing:

- Implement all unit and integration tests specified
  in Section 4.4.
- Use PostgreSQL for concurrency and transaction tests.
- Run the existing unit and integration test suites.
- Resolve compilation errors and regressions.
- Verify simultaneous duplicate uploads create one job.
- Verify expired leases are recovered.
- Verify stale lease owners cannot update jobs.

After implementation, report:

- Components created.
- Existing components modified.
- Database migrations required.
- API endpoints and request contracts.
- Unit and integration test results.
- Any deviations from the supplied implementation
  required by the existing architecture.
- Any remaining limitations.