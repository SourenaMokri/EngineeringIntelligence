BEGIN;
CREATE TABLE public.embedding_corpus_revision (id integer PRIMARY KEY CHECK(id=1), revision bigint NOT NULL DEFAULT 0);
INSERT INTO public.embedding_corpus_revision(id) VALUES(1);
ALTER TABLE public.vector_documents ADD COLUMN source_revision bigint NOT NULL DEFAULT 0;
ALTER TABLE public.vector_documents ALTER COLUMN embedding DROP NOT NULL;
ALTER TABLE public.embedding_versions
    ADD COLUMN indexing_started_at timestamptz,
    ADD COLUMN index_revision bigint NOT NULL DEFAULT 0;
ALTER TABLE public.versioned_embeddings
    ADD COLUMN source_revision bigint NOT NULL DEFAULT 0,
    ADD COLUMN content_snapshot text NOT NULL DEFAULT '';
UPDATE public.embedding_versions v SET indexing_started_at=now()
WHERE EXISTS(SELECT 1 FROM public.versioned_embeddings e WHERE e.embedding_version_id=v.id);
UPDATE public.versioned_embeddings e SET content_snapshot=d.title || E'\n' || d.content
FROM public.vector_documents d WHERE e.document_id=d.id;
CREATE TABLE public.embedding_document_manifests (
    embedding_version_id uuid NOT NULL REFERENCES public.embedding_versions(id),
    document_id text NOT NULL REFERENCES public.vector_documents(id) ON DELETE CASCADE,
    source_revision bigint NOT NULL,
    chunk_count integer NOT NULL CHECK(chunk_count>0),
    PRIMARY KEY(embedding_version_id,document_id)
);
CREATE TABLE public.embedding_reindex_jobs (
    id uuid PRIMARY KEY,
    embedding_version_id uuid NOT NULL REFERENCES public.embedding_versions(id),
    tenant_id text NOT NULL,
    status text NOT NULL CHECK(status IN ('Queued','Running','Completed','Failed','Cancelled')),
    cursor_id text NOT NULL DEFAULT '',
    processed bigint NOT NULL DEFAULT 0,
    skipped bigint NOT NULL DEFAULT 0,
    failed bigint NOT NULL DEFAULT 0,
    passes integer NOT NULL DEFAULT 0,
    cancel_requested boolean NOT NULL DEFAULT false,
    lease_owner uuid,
    lease_until timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    started_at timestamptz,
    completed_at timestamptz,
    error text
);
CREATE UNIQUE INDEX ux_reindex_live_job ON public.embedding_reindex_jobs(embedding_version_id,tenant_id)
WHERE status IN ('Queued','Running');
CREATE TABLE public.embedding_failed_chunks (
    job_id uuid NOT NULL REFERENCES public.embedding_reindex_jobs(id),
    document_id text NOT NULL,
    chunk_id text NOT NULL,
    source_revision bigint NOT NULL,
    error text NOT NULL,
    PRIMARY KEY(job_id,chunk_id)
);
CREATE TABLE public.embedding_version_evaluations (
    id uuid PRIMARY KEY,
    embedding_version_id uuid NOT NULL REFERENCES public.embedding_versions(id),
    tenant_id text NOT NULL,
    index_revision bigint NOT NULL,
    corpus_revision bigint NOT NULL,
    dataset_fingerprint text NOT NULL,
    strategy text NOT NULL,
    passed boolean NOT NULL,
    gate_configuration jsonb NOT NULL,
    evaluation_run_id uuid NOT NULL,
    report jsonb NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE public.embedding_version_switches (
    id uuid PRIMARY KEY, previous_version_id uuid REFERENCES public.embedding_versions(id),
    version_id uuid NOT NULL REFERENCES public.embedding_versions(id),
    rollback boolean NOT NULL, created_at timestamptz NOT NULL DEFAULT now()
);
CREATE FUNCTION public.freeze_embedding_configuration() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF OLD.indexing_started_at IS NOT NULL AND
       ROW(NEW.version,NEW.model_id,NEW.dimensions,NEW.normalize,NEW.chunk_size,NEW.chunk_overlap,
           NEW.chunking_strategy,NEW.preprocessing_version,NEW.distance_metric,NEW.indexing_started_at)
       IS DISTINCT FROM
       ROW(OLD.version,OLD.model_id,OLD.dimensions,OLD.normalize,OLD.chunk_size,OLD.chunk_overlap,
           OLD.chunking_strategy,OLD.preprocessing_version,OLD.distance_metric,OLD.indexing_started_at)
    THEN RAISE EXCEPTION 'Embedding configuration is immutable after indexing starts.'; END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER freeze_embedding_configuration BEFORE UPDATE ON public.embedding_versions
FOR EACH ROW EXECUTE FUNCTION public.freeze_embedding_configuration();
CREATE FUNCTION public.validate_versioned_embedding() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE expected integer; normalized boolean;
BEGIN
    SELECT dimensions,normalize INTO expected,normalized FROM public.embedding_versions WHERE id=NEW.embedding_version_id FOR UPDATE;
    IF expected IS NOT NULL AND vector_dims(NEW.embedding)<>expected THEN
        RAISE EXCEPTION 'Embedding dimensions do not match version.' USING ERRCODE='23514';
    END IF;
    IF vector_norm(NEW.embedding)=0 OR (normalized AND abs(vector_norm(NEW.embedding)-1)>0.001) THEN
        RAISE EXCEPTION 'Embedding magnitude does not match version.' USING ERRCODE='23514';
    END IF;
    UPDATE public.embedding_versions SET indexing_started_at=coalesce(indexing_started_at,now())
    WHERE id=NEW.embedding_version_id;
    RETURN NEW;
END $$;
CREATE TRIGGER validate_versioned_embedding BEFORE INSERT OR UPDATE ON public.versioned_embeddings
FOR EACH ROW EXECUTE FUNCTION public.validate_versioned_embedding();
CREATE FUNCTION public.advance_embedding_revision() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    UPDATE public.embedding_versions SET index_revision=index_revision+1
    WHERE id=CASE WHEN TG_OP='DELETE' THEN OLD.embedding_version_id ELSE NEW.embedding_version_id END;
    RETURN NULL;
END $$;
CREATE TRIGGER advance_embedding_revision AFTER INSERT OR UPDATE OR DELETE ON public.versioned_embeddings
FOR EACH ROW EXECUTE FUNCTION public.advance_embedding_revision();
CREATE FUNCTION public.advance_document_revision() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP='DELETE' THEN
        UPDATE public.embedding_corpus_revision SET revision=revision+1 WHERE id=1;
        DELETE FROM public.versioned_embeddings WHERE document_id=OLD.id;
        RETURN OLD;
    END IF;
    IF TG_OP='INSERT' OR ROW(NEW.title,NEW.content,NEW.metadata,NEW.tenant_id)
       IS DISTINCT FROM ROW(OLD.title,OLD.content,OLD.metadata,OLD.tenant_id) THEN
        UPDATE public.embedding_corpus_revision SET revision=revision+1 WHERE id=1 RETURNING revision INTO NEW.source_revision;
    END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER advance_document_revision BEFORE INSERT OR UPDATE OR DELETE ON public.vector_documents
FOR EACH ROW EXECUTE FUNCTION public.advance_document_revision();
CREATE INDEX ix_documents_revision ON public.vector_documents(source_revision,id);
COMMIT;
