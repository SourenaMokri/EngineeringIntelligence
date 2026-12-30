BEGIN;
CREATE TABLE IF NOT EXISTS public.versioned_embeddings
(
    id UUID PRIMARY KEY,
    embedding_version_id UUID NOT NULL REFERENCES public.embedding_versions(id),
    document_id UUID NOT NULL,
    chunk_id UUID NOT NULL,
    content_hash VARCHAR(64) NOT NULL,
    embedding VECTOR NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (embedding_version_id, chunk_id)
);

CREATE INDEX IF NOT EXISTS ix_versioned_embeddings_version
ON public.versioned_embeddings (embedding_version_id);

CREATE INDEX IF NOT EXISTS ix_versioned_embeddings_document
ON public.versioned_embeddings (document_id);
COMMIT;
