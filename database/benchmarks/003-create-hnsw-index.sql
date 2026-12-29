\set ON_ERROR_STOP on
\timing on
-- Only the synthetic table is indexed here. No application rows are changed.
CREATE INDEX IF NOT EXISTS ix_benchmark_documents_embedding_hnsw
ON vector_search_benchmark.documents
USING hnsw (embedding vector_cosine_ops)
WITH (m = 16, ef_construction = 64);
ANALYZE vector_search_benchmark.documents;
