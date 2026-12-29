\set ON_ERROR_STOP on
SELECT pg_size_pretty(pg_relation_size('vector_search_benchmark.documents')) AS table_main_fork,
       pg_size_pretty(pg_table_size('vector_search_benchmark.documents')) AS table_including_toast,
       pg_size_pretty(pg_indexes_size('vector_search_benchmark.documents')) AS all_indexes,
       pg_size_pretty(pg_relation_size('vector_search_benchmark.ix_benchmark_documents_embedding_hnsw')) AS hnsw_index,
       pg_size_pretty(pg_total_relation_size('vector_search_benchmark.documents')) AS total;
