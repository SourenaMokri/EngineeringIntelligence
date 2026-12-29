-- Removes only the index; documents and their embeddings are preserved.
BEGIN;
DROP INDEX IF EXISTS public.ix_vector_documents_embedding_hnsw;
COMMIT;
