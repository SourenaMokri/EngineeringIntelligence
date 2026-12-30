BEGIN;
CREATE TABLE IF NOT EXISTS public.embedding_versions
(
    id UUID PRIMARY KEY,
    version VARCHAR(50) NOT NULL UNIQUE,
    model_id VARCHAR(200) NOT NULL,
    dimensions INTEGER NOT NULL,
    normalize BOOLEAN NOT NULL,
    chunk_size INTEGER NOT NULL,
    chunk_overlap INTEGER NOT NULL,
    chunking_strategy VARCHAR(100) NOT NULL,
    preprocessing_version VARCHAR(50) NOT NULL,
    distance_metric VARCHAR(50) NOT NULL,
    status VARCHAR(30) NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    activated_at TIMESTAMPTZ NULL,
    CHECK (dimensions > 0),
    CHECK (chunk_size > 0),
    CHECK (chunk_overlap >= 0 AND chunk_overlap < chunk_size),
    CHECK (status IN ('Draft', 'Building', 'Ready', 'Active', 'Retired', 'Failed'))
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_embedding_versions_active
ON public.embedding_versions (status)
WHERE status = 'Active';
COMMIT;
