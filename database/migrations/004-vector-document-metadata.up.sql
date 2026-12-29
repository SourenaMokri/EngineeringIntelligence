-- Development backfill only. Never assign an implicit tenant to future writes.
BEGIN;
DO $$
DECLARE installed_version text;
BEGIN
    SELECT extversion INTO installed_version FROM pg_extension WHERE extname = 'vector';
    IF installed_version IS NULL OR string_to_array(split_part(installed_version, '-', 1), '.')::int[] < ARRAY[0,8,0] THEN
        RAISE EXCEPTION 'Filtered HNSW iterative scans require pgvector >= 0.8.0; installed: %', installed_version;
    END IF;
END $$;
ALTER TABLE public.vector_documents ADD COLUMN IF NOT EXISTS tenant_id text NOT NULL DEFAULT 'tenant-a';
ALTER TABLE public.vector_documents ALTER COLUMN tenant_id DROP DEFAULT;
ALTER TABLE public.vector_documents ADD COLUMN IF NOT EXISTS metadata jsonb NOT NULL DEFAULT '{}'::jsonb;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public.vector_documents'::regclass AND conname = 'metadata_is_object') THEN
        ALTER TABLE public.vector_documents ADD CONSTRAINT metadata_is_object CHECK (jsonb_typeof(metadata) = 'object');
    END IF;
END $$;
CREATE INDEX IF NOT EXISTS ix_vector_documents_tenant_id ON public.vector_documents (tenant_id);
CREATE INDEX IF NOT EXISTS ix_vector_documents_metadata ON public.vector_documents USING gin (metadata jsonb_path_ops);
COMMIT;
