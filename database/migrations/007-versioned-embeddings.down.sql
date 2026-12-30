BEGIN;
DO $$
BEGIN
    IF to_regclass('public.versioned_embeddings') IS NOT NULL THEN
        IF EXISTS (SELECT 1 FROM public.versioned_embeddings) THEN
            RAISE EXCEPTION 'Cannot roll back versioned embeddings while embedding records exist.';
        END IF;
    END IF;
END $$;
DROP TABLE IF EXISTS public.versioned_embeddings;
COMMIT;
