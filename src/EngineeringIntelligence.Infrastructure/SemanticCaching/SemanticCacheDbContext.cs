using EngineeringIntelligence.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace EngineeringIntelligence.Infrastructure;

public sealed class SemanticCacheEntry
{
    public Guid Id { get; set; }
    public string OwnerHash { get; set; } = "";
    public string ScopeHash { get; set; } = "";
    public long Generation { get; set; }
    public string Question { get; set; } = "";
    public string QuestionHash { get; set; } = "";
    public Vector? Embedding { get; set; }
    public int Dimensions { get; set; }
    public string Response { get; set; } = "";
    public string EmbeddingVersion { get; set; } = "";
    public string GenerationModelId { get; set; } = "";
    public string PromptVersion { get; set; } = "";
    public string CacheVersion { get; set; } = "";
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public decimal EstimatedGenerationCost { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? LastAccessedAt { get; set; }
    public long HitCount { get; set; }
}
public sealed class SemanticCacheGeneration
{
    public string OwnerHash { get; set; } = "";
    public long Generation { get; set; }
}
public sealed class SemanticCacheDbContext(DbContextOptions<SemanticCacheDbContext> options) : DbContext(options)
{
    public DbSet<SemanticCacheEntry> Entries => Set<SemanticCacheEntry>();
    public DbSet<SemanticCacheGeneration> Generations => Set<SemanticCacheGeneration>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasPostgresExtension("vector");
        var entry = model.Entity<SemanticCacheEntry>();
        entry.ToTable("semantic_cache_entries", table =>
        {
            table.HasCheckConstraint("ck_cache_lifetime", "expires_at > created_at");
            table.HasCheckConstraint("ck_cache_dimensions", "(embedding IS NULL AND dimensions = 0) OR (embedding IS NOT NULL AND dimensions IN (256,512,1024) AND vector_dims(embedding) = dimensions AND vector_norm(embedding) > 0)");
            table.HasCheckConstraint("ck_cache_usage", "input_tokens >= 0 AND output_tokens >= 0 AND estimated_generation_cost >= 0 AND hit_count >= 0");
            table.HasCheckConstraint("ck_cache_lengths", "length(question) BETWEEN 1 AND 50000 AND length(response) BETWEEN 1 AND 100000");
        });
        entry.HasKey(e => e.Id);
        entry.Property(e => e.Embedding).HasColumnType("vector");
        foreach (var name in new[] { "OwnerHash", "ScopeHash", "QuestionHash" }) entry.Property<string>(name).HasMaxLength(64);
        entry.Property(e => e.EstimatedGenerationCost).HasPrecision(20, 12);
        entry.HasIndex(e => new { e.ScopeHash, e.QuestionHash }).IsUnique();
        entry.HasIndex(e => new { e.OwnerHash, e.Generation });
        entry.HasIndex(e => new { e.ScopeHash, e.EmbeddingVersion, e.Dimensions, e.ExpiresAt });
        entry.HasIndex(e => e.ExpiresAt);
        var generation = model.Entity<SemanticCacheGeneration>();
        generation.ToTable("semantic_cache_generations");
        generation.HasKey(e => e.OwnerHash);
        generation.Property(e => e.OwnerHash).HasMaxLength(64);
        entry.HasOne<SemanticCacheGeneration>().WithMany().HasForeignKey(e => e.OwnerHash).OnDelete(DeleteBehavior.Restrict);
        foreach (var entity in model.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
                property.SetColumnName(System.Text.RegularExpressions.Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant());
    }
}
// Scaffolding never opens a connection. Operational migration credentials come from the environment.
public sealed class SemanticCacheDesignTimeFactory : IDesignTimeDbContextFactory<SemanticCacheDbContext>
{
    public SemanticCacheDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<SemanticCacheDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__VectorDatabase")
            ?? "Host=localhost;Database=ai_engineering;Username=ai_user", o => o.UseVector()).Options);
}
