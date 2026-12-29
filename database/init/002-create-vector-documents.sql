CREATE TABLE IF NOT EXISTS vector_documents
(
    id TEXT PRIMARY KEY,

    title TEXT NOT NULL,

    content TEXT NOT NULL,

    embedding VECTOR(1024) NOT NULL,

    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),

    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),

    CONSTRAINT embedding_nonzero
        CHECK (vector_norm(embedding) > 0)
);
