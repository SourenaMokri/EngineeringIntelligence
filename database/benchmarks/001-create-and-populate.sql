\set ON_ERROR_STOP on
\timing on
-- Deliberately fails if this benchmark schema already exists. Run 999 first to reset.
BEGIN;
CREATE SCHEMA vector_search_benchmark;
CREATE TABLE vector_search_benchmark.settings (dimensions integer NOT NULL);
DO $$
DECLARE dimensions integer;
BEGIN
    SELECT atttypmod INTO dimensions FROM pg_attribute
    WHERE attrelid = 'public.vector_documents'::regclass AND attname = 'embedding' AND NOT attisdropped;
    IF dimensions IS NULL OR dimensions < 1 OR dimensions > 2000 THEN
        RAISE EXCEPTION 'Expected a fixed vector dimension supported by HNSW, found %', dimensions;
    END IF;
    INSERT INTO vector_search_benchmark.settings VALUES (dimensions);
    EXECUTE format('CREATE TABLE vector_search_benchmark.documents (id integer PRIMARY KEY, embedding vector(%s) NOT NULL)', dimensions);
    EXECUTE format('CREATE TABLE vector_search_benchmark.queries (id integer PRIMARY KEY, embedding vector(%s) NOT NULL)', dimensions);
END $$;

-- VOLATILE is intentional: evaluate a fresh vector for EACH document/query.
-- An uncorrelated ARRAY subquery in INSERT SELECT could generate one reused vector.
CREATE FUNCTION vector_search_benchmark.random_embedding(dimensions integer) RETURNS vector
LANGUAGE sql VOLATILE AS $$
    SELECT ARRAY(SELECT (random() * 2 - 1)::real FROM generate_series(1, dimensions))::vector;
$$;
INSERT INTO vector_search_benchmark.documents
SELECT id, vector_search_benchmark.random_embedding(s.dimensions)
FROM generate_series(1, 20000) id CROSS JOIN vector_search_benchmark.settings s;
INSERT INTO vector_search_benchmark.queries
SELECT id, vector_search_benchmark.random_embedding(s.dimensions)
FROM generate_series(1, 10) id CROSS JOIN vector_search_benchmark.settings s;

CREATE TABLE vector_search_benchmark.exact_results
    (query_id integer, document_id integer, rank integer, score double precision, PRIMARY KEY (query_id, document_id));
CREATE TABLE vector_search_benchmark.ann_results
    (ef_search integer, query_id integer, document_id integer, rank integer, score double precision, PRIMARY KEY (ef_search, query_id, document_id));
CREATE TABLE vector_search_benchmark.plans
    (scenario text, ef_search integer, query_id integer, plan jsonb);
ANALYZE vector_search_benchmark.documents;
COMMIT;
SELECT (SELECT dimensions FROM vector_search_benchmark.settings) AS dimensions,
       count(*) AS documents, count(DISTINCT md5(embedding::text)) AS distinct_vectors
FROM vector_search_benchmark.documents;
