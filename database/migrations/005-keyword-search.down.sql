BEGIN;
DROP INDEX IF EXISTS public.ix_vector_documents_search_vector;
ALTER TABLE public.vector_documents DROP COLUMN IF EXISTS search_vector;
COMMIT;
