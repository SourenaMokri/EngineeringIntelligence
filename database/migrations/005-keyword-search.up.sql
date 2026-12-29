BEGIN;
ALTER TABLE public.vector_documents
ADD COLUMN IF NOT EXISTS search_vector tsvector
GENERATED ALWAYS AS (to_tsvector('english'::regconfig, coalesce(content, ''))) STORED;

CREATE INDEX IF NOT EXISTS ix_vector_documents_search_vector
ON public.vector_documents USING gin (search_vector);
COMMIT;
