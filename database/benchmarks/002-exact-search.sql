\set ON_ERROR_STOP on
\timing on
BEGIN;
-- Also remains exact if rerun after creating the HNSW index.
SET LOCAL enable_indexscan = off;
SET LOCAL enable_bitmapscan = off;
SET LOCAL enable_seqscan = on;
DELETE FROM vector_search_benchmark.exact_results;
DELETE FROM vector_search_benchmark.plans WHERE scenario = 'exact';
DO $$
DECLARE q record; measured_plan jsonb;
BEGIN
    FOR q IN SELECT * FROM vector_search_benchmark.queries ORDER BY id LOOP
        INSERT INTO vector_search_benchmark.exact_results
        SELECT q.id, nearest.id, row_number() OVER (ORDER BY nearest.distance, nearest.id), 1 - nearest.distance
        FROM (SELECT id, embedding <=> q.embedding AS distance FROM vector_search_benchmark.documents
              ORDER BY embedding <=> q.embedding ASC LIMIT 10) nearest;
        EXECUTE 'EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) SELECT id, 1 - (embedding <=> $1) AS score
                 FROM vector_search_benchmark.documents ORDER BY embedding <=> $1 ASC LIMIT 10'
            INTO measured_plan USING q.embedding;
        INSERT INTO vector_search_benchmark.plans VALUES ('exact', NULL, q.id, measured_plan);
    END LOOP;
END $$;
EXPLAIN (ANALYZE, BUFFERS)
SELECT id, 1 - (embedding <=> (SELECT embedding FROM vector_search_benchmark.queries WHERE id = 1)) AS score
FROM vector_search_benchmark.documents
ORDER BY embedding <=> (SELECT embedding FROM vector_search_benchmark.queries WHERE id = 1) ASC LIMIT 10;
COMMIT;
SELECT count(*) AS saved_exact_results FROM vector_search_benchmark.exact_results;
