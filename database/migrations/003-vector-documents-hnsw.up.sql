-- Manual, transactional migration; never runs at API startup.
BEGIN;
DO $$
DECLARE
    installed_version text;
    dimensions integer;
BEGIN
    SELECT extversion INTO installed_version FROM pg_extension WHERE extname = 'vector';
    IF installed_version IS NULL OR string_to_array(split_part(installed_version, '-', 1), '.')::int[] < ARRAY[0,5,0] THEN
        RAISE EXCEPTION 'HNSW requires pgvector >= 0.5.0; installed: %', installed_version;
    END IF;
    SELECT atttypmod INTO dimensions FROM pg_attribute
    WHERE attrelid = 'public.vector_documents'::regclass AND attname = 'embedding' AND NOT attisdropped;
    IF dimensions IS DISTINCT FROM 1024 THEN
        RAISE EXCEPTION 'Expected the existing vector(1024) schema; found dimensions %', dimensions;
    END IF;
END $$;

CREATE INDEX IF NOT EXISTS ix_vector_documents_embedding_hnsw
ON public.vector_documents
USING hnsw (embedding vector_cosine_ops)
WITH (m = 16, ef_construction = 64);
COMMIT;
