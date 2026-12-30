BEGIN;
DO $$
BEGIN
    IF to_regclass('public.embedding_versions') IS NOT NULL THEN
        IF EXISTS (SELECT 1 FROM public.embedding_versions) THEN
            RAISE EXCEPTION 'Cannot roll back embedding versions while version records exist.';
        END IF;
    END IF;
END $$;
DROP TABLE IF EXISTS public.embedding_versions;
COMMIT;
