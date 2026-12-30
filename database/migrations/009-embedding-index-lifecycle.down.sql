-- Durable job, revision and evaluation history must not be discarded by a downgrade.
DO $$ BEGIN RAISE EXCEPTION 'Module 3.11 downgrade requires a data-preserving restore plan.'; END $$;
