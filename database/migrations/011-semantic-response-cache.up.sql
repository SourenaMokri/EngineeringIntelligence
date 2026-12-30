CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261230213333_AddSemanticResponseCache') THEN
    CREATE EXTENSION IF NOT EXISTS vector;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261230213333_AddSemanticResponseCache') THEN
    CREATE TABLE semantic_cache_generations (
        owner_hash character varying(64) NOT NULL,
        generation bigint NOT NULL,
        CONSTRAINT "PK_semantic_cache_generations" PRIMARY KEY (owner_hash)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261230213333_AddSemanticResponseCache') THEN
    CREATE TABLE semantic_cache_entries (
        id uuid NOT NULL,
        owner_hash character varying(64) NOT NULL,
        scope_hash character varying(64) NOT NULL,
        generation bigint NOT NULL,
        question text NOT NULL,
        question_hash character varying(64) NOT NULL,
        embedding vector,
        dimensions integer NOT NULL,
        response text NOT NULL,
        embedding_version text NOT NULL,
        generation_model_id text NOT NULL,
        prompt_version text NOT NULL,
        cache_version text NOT NULL,
        input_tokens integer NOT NULL,
        output_tokens integer NOT NULL,
        estimated_generation_cost numeric(20,12) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        expires_at timestamp with time zone NOT NULL,
        last_accessed_at timestamp with time zone,
        hit_count bigint NOT NULL,
        CONSTRAINT "PK_semantic_cache_entries" PRIMARY KEY (id),
        CONSTRAINT ck_cache_dimensions CHECK ((embedding IS NULL AND dimensions = 0) OR (embedding IS NOT NULL AND dimensions IN (256,512,1024) AND vector_dims(embedding) = dimensions AND vector_norm(embedding) > 0)),
        CONSTRAINT ck_cache_lengths CHECK (length(question) BETWEEN 1 AND 50000 AND length(response) BETWEEN 1 AND 100000),
        CONSTRAINT ck_cache_lifetime CHECK (expires_at > created_at),
        CONSTRAINT ck_cache_usage CHECK (input_tokens >= 0 AND output_tokens >= 0 AND estimated_generation_cost >= 0 AND hit_count >= 0),
        CONSTRAINT "FK_semantic_cache_entries_semantic_cache_generations_owner_hash" FOREIGN KEY (owner_hash) REFERENCES semantic_cache_generations (owner_hash) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261230213333_AddSemanticResponseCache') THEN
    CREATE INDEX "IX_semantic_cache_entries_expires_at" ON semantic_cache_entries (expires_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261230213333_AddSemanticResponseCache') THEN
    CREATE INDEX "IX_semantic_cache_entries_owner_hash_generation" ON semantic_cache_entries (owner_hash, generation);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261230213333_AddSemanticResponseCache') THEN
    CREATE INDEX "IX_semantic_cache_entries_scope_hash_embedding_version_dimensi~" ON semantic_cache_entries (scope_hash, embedding_version, dimensions, expires_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261230213333_AddSemanticResponseCache') THEN
    CREATE UNIQUE INDEX "IX_semantic_cache_entries_scope_hash_question_hash" ON semantic_cache_entries (scope_hash, question_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261230213333_AddSemanticResponseCache') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261230213333_AddSemanticResponseCache', '10.0.12');
    END IF;
END $EF$;
COMMIT;

