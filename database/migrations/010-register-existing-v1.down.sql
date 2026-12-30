DO $$ BEGIN RAISE EXCEPTION 'Registered legacy embeddings are retained; use transactional version rollback.'; END $$;
