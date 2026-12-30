BEGIN;
LOCK TABLE public.versioned_embeddings IN ACCESS EXCLUSIVE MODE;
DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM public.versioned_embeddings
        WHERE document_id::text !~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
           OR chunk_id::text !~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
    ) THEN
        RAISE EXCEPTION 'Cannot restore UUID identifiers without changing existing document or chunk identifiers.';
    END IF;
END $$;
ALTER TABLE public.versioned_embeddings
    ALTER COLUMN document_id TYPE UUID USING document_id::uuid,
    ALTER COLUMN chunk_id TYPE UUID USING chunk_id::uuid;
COMMIT;
