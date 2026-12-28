\set ON_ERROR_STOP on
-- Explicit names only. Never drop application tables, extensions or schemas.
BEGIN;
DROP TABLE IF EXISTS vector_search_benchmark.ann_results;
DROP TABLE IF EXISTS vector_search_benchmark.exact_results;
DROP TABLE IF EXISTS vector_search_benchmark.plans;
DROP TABLE IF EXISTS vector_search_benchmark.queries;
DROP TABLE IF EXISTS vector_search_benchmark.documents;
DROP TABLE IF EXISTS vector_search_benchmark.settings;
DROP FUNCTION IF EXISTS vector_search_benchmark.random_embedding(integer);
-- No CASCADE: unexpected objects in this schema cause rollback rather than deletion.
DROP SCHEMA IF EXISTS vector_search_benchmark;
COMMIT;
