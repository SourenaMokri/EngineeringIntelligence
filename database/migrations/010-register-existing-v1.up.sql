-- Verified repository defaults: Titan V2, 1024 dimensions, normalized,
-- input = title + newline + content. Do not run against a different legacy configuration.
BEGIN;
LOCK TABLE public.vector_documents IN SHARE ROW EXCLUSIVE MODE;
SELECT revision FROM public.embedding_corpus_revision WHERE id=1 FOR UPDATE;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM public.vector_documents WHERE embedding IS NULL OR vector_dims(embedding)<>1024
               OR abs(vector_norm(embedding)-1)>0.001 OR length(title || E'\n' || content)>50000) THEN
        RAISE EXCEPTION 'Legacy vectors are incompatible with the verified v1 configuration; no data changed.';
    END IF;
    IF EXISTS(SELECT 1 FROM public.embedding_versions WHERE version='v1' AND
       (model_id<>'amazon.titan-embed-text-v2:0' OR dimensions<>1024 OR NOT normalize OR chunk_size<>50000
        OR chunk_overlap<>0 OR chunking_strategy<>'WholeDocument' OR preprocessing_version<>'TitleContentV1'
        OR distance_metric<>'Cosine')) THEN RAISE EXCEPTION 'Existing v1 has a different configuration.'; END IF;
    IF EXISTS(SELECT 1 FROM public.embedding_versions WHERE status='Active' AND version<>'v1') THEN
        RAISE EXCEPTION 'Another version is already active; register legacy embeddings explicitly.';
    END IF;
END $$;
INSERT INTO public.embedding_versions(id,version,model_id,dimensions,normalize,chunk_size,chunk_overlap,
    chunking_strategy,preprocessing_version,distance_metric,status,activated_at,indexing_started_at)
VALUES('00000000-0000-0000-0000-000000000001','v1','amazon.titan-embed-text-v2:0',1024,true,50000,0,
    'WholeDocument','TitleContentV1','Cosine','Active',now(),now()) ON CONFLICT(version) DO NOTHING;
UPDATE public.embedding_versions SET status='Active',activated_at=coalesce(activated_at,now()),
    indexing_started_at=coalesce(indexing_started_at,now()) WHERE version='v1';
INSERT INTO public.versioned_embeddings(id,embedding_version_id,document_id,chunk_id,content_hash,embedding,
    source_revision,content_snapshot,created_at,updated_at)
SELECT gen_random_uuid(),v.id,d.id,d.id,upper(encode(sha256(convert_to(d.title || E'\n' || d.content,'UTF8')),'hex')),
    d.embedding,d.source_revision,d.title || E'\n' || d.content,d.created_at,d.updated_at
FROM public.vector_documents d CROSS JOIN public.embedding_versions v WHERE v.version='v1'
ON CONFLICT(embedding_version_id,chunk_id) DO NOTHING;
INSERT INTO public.embedding_document_manifests(embedding_version_id,document_id,source_revision,chunk_count)
SELECT v.id,d.id,d.source_revision,1 FROM public.vector_documents d CROSS JOIN public.embedding_versions v
WHERE v.version='v1' AND EXISTS(SELECT 1 FROM public.versioned_embeddings e WHERE e.embedding_version_id=v.id
    AND e.chunk_id=d.id AND e.document_id=d.id AND e.source_revision=d.source_revision
    AND e.content_hash=upper(encode(sha256(convert_to(d.title || E'\n' || d.content,'UTF8')),'hex')))
ON CONFLICT DO NOTHING;
COMMIT;
