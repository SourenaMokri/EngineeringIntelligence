# Module 4, Section 4.2 — Basic end-to-end RAG

The implemented contract, architecture, prerequisites, metadata behavior, active-version
embedding storage, reusable missing-embedding backfill operation, SQL inspection,
complete manual Postman requests and known limitations are consolidated in
[the Section 4.2 guide](../section-4.2/README.md).

Reuse the existing Module 2 generation and Module 3 retrieval/versioning pipelines.
Preserve string document/chunk IDs, nullable metadata, tenant isolation, separate
retrieval/reranking scores and any capabilities already implemented in later sections.
Do not run automated tests, call external AI services, apply migrations or mutate
source documents during an implementation audit. Compile affected application projects.
The obsolete Section 4.1-only instructions previously stored here are superseded.
