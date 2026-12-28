-- Refuses to discard populated metadata or tenant boundaries. Restore a backup or
-- explicitly plan a data-preserving downgrade if this precondition is not met.
BEGIN;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM public.vector_documents WHERE tenant_id <> 'tenant-a' OR metadata <> '{}'::jsonb) THEN
        RAISE EXCEPTION 'Rollback would discard metadata or tenant ownership; refusing downgrade';
    END IF;
END $$;
DROP INDEX IF EXISTS public.ix_vector_documents_metadata;
DROP INDEX IF EXISTS public.ix_vector_documents_tenant_id;
ALTER TABLE public.vector_documents DROP CONSTRAINT IF EXISTS metadata_is_object;
ALTER TABLE public.vector_documents DROP COLUMN IF EXISTS metadata;
ALTER TABLE public.vector_documents DROP COLUMN IF EXISTS tenant_id;
COMMIT;
