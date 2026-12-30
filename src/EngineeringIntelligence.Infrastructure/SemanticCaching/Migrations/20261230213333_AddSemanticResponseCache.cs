using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace EngineeringIntelligence.Infrastructure.SemanticCaching.Migrations
{
    /// <inheritdoc />
    public partial class AddSemanticResponseCache : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:vector", ",,");

            migrationBuilder.CreateTable(
                name: "semantic_cache_generations",
                columns: table => new
                {
                    owner_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_semantic_cache_generations", x => x.owner_hash);
                });

            migrationBuilder.CreateTable(
                name: "semantic_cache_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    scope_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    question = table.Column<string>(type: "text", nullable: false),
                    question_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    embedding = table.Column<Vector>(type: "vector", nullable: true),
                    dimensions = table.Column<int>(type: "integer", nullable: false),
                    response = table.Column<string>(type: "text", nullable: false),
                    embedding_version = table.Column<string>(type: "text", nullable: false),
                    generation_model_id = table.Column<string>(type: "text", nullable: false),
                    prompt_version = table.Column<string>(type: "text", nullable: false),
                    cache_version = table.Column<string>(type: "text", nullable: false),
                    input_tokens = table.Column<int>(type: "integer", nullable: false),
                    output_tokens = table.Column<int>(type: "integer", nullable: false),
                    estimated_generation_cost = table.Column<decimal>(type: "numeric(20,12)", precision: 20, scale: 12, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_accessed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    hit_count = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_semantic_cache_entries", x => x.id);
                    table.CheckConstraint("ck_cache_dimensions", "(embedding IS NULL AND dimensions = 0) OR (embedding IS NOT NULL AND dimensions IN (256,512,1024) AND vector_dims(embedding) = dimensions AND vector_norm(embedding) > 0)");
                    table.CheckConstraint("ck_cache_lengths", "length(question) BETWEEN 1 AND 50000 AND length(response) BETWEEN 1 AND 100000");
                    table.CheckConstraint("ck_cache_lifetime", "expires_at > created_at");
                    table.CheckConstraint("ck_cache_usage", "input_tokens >= 0 AND output_tokens >= 0 AND estimated_generation_cost >= 0 AND hit_count >= 0");
                    table.ForeignKey(
                        name: "FK_semantic_cache_entries_semantic_cache_generations_owner_hash",
                        column: x => x.owner_hash,
                        principalTable: "semantic_cache_generations",
                        principalColumn: "owner_hash",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_semantic_cache_entries_expires_at",
                table: "semantic_cache_entries",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "IX_semantic_cache_entries_owner_hash_generation",
                table: "semantic_cache_entries",
                columns: new[] { "owner_hash", "generation" });

            migrationBuilder.CreateIndex(
                name: "IX_semantic_cache_entries_scope_hash_embedding_version_dimensi~",
                table: "semantic_cache_entries",
                columns: new[] { "scope_hash", "embedding_version", "dimensions", "expires_at" });

            migrationBuilder.CreateIndex(
                name: "IX_semantic_cache_entries_scope_hash_question_hash",
                table: "semantic_cache_entries",
                columns: new[] { "scope_hash", "question_hash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "semantic_cache_entries");

            migrationBuilder.DropTable(
                name: "semantic_cache_generations");
        }
    }
}
