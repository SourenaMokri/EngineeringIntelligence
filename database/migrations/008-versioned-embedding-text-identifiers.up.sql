BEGIN;
ALTER TABLE public.versioned_embeddings
    ALTER COLUMN document_id TYPE TEXT USING document_id::text,
    ALTER COLUMN chunk_id TYPE TEXT USING chunk_id::text;
COMMIT;
