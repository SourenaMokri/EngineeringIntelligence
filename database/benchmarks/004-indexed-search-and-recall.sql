\set ON_ERROR_STOP on
\timing on
BEGIN;
DELETE FROM vector_search_benchmark.ann_results;
DELETE FROM vector_search_benchmark.plans WHERE scenario = 'hnsw';
DO $$
DECLARE ef integer; q record; measured_plan jsonb;
BEGIN
    IF (SELECT count(*) FROM vector_search_benchmark.exact_results) <> 100 THEN
        RAISE EXCEPTION 'Run 002 to save exact top-10 results for all ten queries first';
    END IF;
    FOREACH ef IN ARRAY ARRAY[10,40,100,200] LOOP
        PERFORM set_config('hnsw.ef_search', ef::text, true);
        FOR q IN SELECT * FROM vector_search_benchmark.queries ORDER BY id LOOP
            -- Do not force index usage: save what the natural planner actually chose.
            EXECUTE 'EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) SELECT id, 1 - (embedding <=> $1) AS score
                     FROM vector_search_benchmark.documents ORDER BY embedding <=> $1 ASC LIMIT 10'
                INTO measured_plan USING q.embedding;
            INSERT INTO vector_search_benchmark.plans VALUES ('hnsw', ef, q.id, measured_plan);
            INSERT INTO vector_search_benchmark.ann_results
            SELECT ef, q.id, nearest.id, row_number() OVER (ORDER BY nearest.distance), 1 - nearest.distance
            FROM (SELECT id, embedding <=> q.embedding AS distance FROM vector_search_benchmark.documents
                  ORDER BY embedding <=> q.embedding ASC LIMIT 10) nearest;
        END LOOP;
    END LOOP;
END $$;
-- A representative human-readable plan; JSON plans for every ef/query are saved.
SELECT set_config('hnsw.ef_search', '40', true);
EXPLAIN (ANALYZE, BUFFERS)
SELECT id, 1 - (embedding <=> (SELECT embedding FROM vector_search_benchmark.queries WHERE id = 1)) AS score
FROM vector_search_benchmark.documents
ORDER BY embedding <=> (SELECT embedding FROM vector_search_benchmark.queries WHERE id = 1) ASC LIMIT 10;
COMMIT;

WITH per_query AS (
    SELECT ef, q.id AS query_id, count(e.document_id) / 10.0 AS recall_at_10
    FROM unnest(ARRAY[10,40,100,200]) ef
    CROSS JOIN vector_search_benchmark.queries q
    LEFT JOIN vector_search_benchmark.ann_results a ON a.ef_search = ef AND a.query_id = q.id
    LEFT JOIN vector_search_benchmark.exact_results e ON e.query_id = a.query_id AND e.document_id = a.document_id
    GROUP BY ef, q.id
)
SELECT ef AS ef_search, avg(recall_at_10) AS mean_recall_at_10, min(recall_at_10) AS min_recall_at_10
FROM per_query GROUP BY ef ORDER BY ef;

SELECT scenario, ef_search, count(*) AS query_plans,
       round(avg((plan->0->>'Execution Time')::numeric),3) AS mean_execution_ms,
       round(avg((plan->0->'Plan'->>'Shared Hit Blocks')::numeric),1) AS mean_shared_hit_blocks,
       round(avg((plan->0->'Plan'->>'Shared Read Blocks')::numeric),1) AS mean_shared_read_blocks,
       bool_and(position('ix_benchmark_documents_embedding_hnsw' in plan::text) > 0) AS all_plans_used_hnsw
FROM vector_search_benchmark.plans GROUP BY scenario, ef_search ORDER BY scenario, ef_search;
