using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class SemanticCacheOptions
{
    public const string SectionName = "SemanticCache";
    public bool Enabled { get; set; }
    public bool ExactCacheEnabled { get; set; } = true;
    public bool SemanticCacheEnabled { get; set; } = true;
    public double SimilarityThreshold { get; set; } = .95;
    public int ExactCacheTtlMinutes { get; set; } = 30;
    public int SemanticCacheTtlMinutes { get; set; } = 1440;
    public int MaxQuestionLength { get; set; } = 2000;
    public int MaxResponseLength { get; set; } = 20000;
    public int CandidateCount { get; set; } = 5;
    public string CacheNamespace { get; set; } = "engineering";
    public string CacheVersion { get; set; } = "v1";
    public int InfrastructureTimeoutMilliseconds { get; set; } = 1500;
    public int CleanupIntervalSeconds { get; set; } = 300;
    public int CleanupBatchSize { get; set; } = 500;
    public int EvaluationTimeoutSeconds { get; set; } = 300;
    public string RedisConnection { get; set; } = "localhost:6379";
    public string DevelopmentUserId { get; set; } = "semantic-cache-lab-user";
    public string PermissionVersion { get; set; } = "lab-v1";
    public bool IsValid() => double.IsFinite(SimilarityThreshold) && SimilarityThreshold is >= 0 and <= 1
        && ExactCacheTtlMinutes is >= 1 and <= 10080 && SemanticCacheTtlMinutes is >= 1 and <= 43200
        && MaxQuestionLength is >= 20 and <= 50000 && MaxResponseLength is >= 20 and <= 100000
        && CandidateCount is >= 1 and <= 100 && InfrastructureTimeoutMilliseconds is >= 50 and <= 10000
        && CleanupIntervalSeconds is >= 10 and <= 86400 && CleanupBatchSize is >= 1 and <= 5000
        && EvaluationTimeoutSeconds is >= 10 and <= 3600
        && System.Text.RegularExpressions.Regex.IsMatch(CacheNamespace, "^[a-zA-Z0-9_-]{1,64}$")
        && !string.IsNullOrWhiteSpace(CacheVersion) && CacheVersion.Length <= 64
        && !string.IsNullOrWhiteSpace(RedisConnection) && !string.IsNullOrWhiteSpace(DevelopmentUserId)
        && !string.IsNullOrWhiteSpace(PermissionVersion);
}

// This context is supplied by the host, never bound from HTTP input.
public sealed record CacheIdentity(string TenantId, string UserId, string PermissionVersion);
public interface ICacheIdentityContext { CacheIdentity Identity { get; } }
public sealed record CacheExecutionContext(CacheIdentity Identity, string ModelId, string SystemPrompt,
    string PromptVersion, EmbeddingProfile Embedding, string Language = "en",
    string UseCase = "general-engineering-knowledge", int MaxTokens = 512, float Temperature = .2f);
public interface ICacheContextResolver { Task<CacheExecutionContext> ResolveAsync(CancellationToken token); }
public sealed record CacheScope(string OwnerHash, string ScopeHash, long Generation);
public sealed record CachedAnswer(Guid Id, string OwnerHash, string ScopeHash, long Generation,
    string Question, string QuestionHash, string Response, string EmbeddingVersion, int Dimensions,
    string GenerationModelId, string PromptVersion, string CacheVersion, int InputTokens, int OutputTokens,
    decimal EstimatedGenerationCost, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? LastAccessedAt = null, long HitCount = 0);
public sealed record SemanticCacheCandidate(CachedAnswer Answer, double Similarity);
public sealed record CacheUsage(int GenerationInputTokens, int GenerationOutputTokens, int EmbeddingInputTokens,
    decimal EstimatedInferenceCost, decimal EstimatedAvoidedGenerationCost)
{
    public int UnknownInferenceAttempts { get; init; }
    public decimal EstimatedEmbeddingCost { get; init; }
    public bool IsComplete => UnknownInferenceAttempts == 0;
}
public sealed record SemanticCacheResponse(string Response, string CacheStatus, double? SimilarityScore,
    Guid? CacheEntryId, double CacheLookupDurationMs, double TotalRequestDurationMs,
    bool BedrockGenerationCalled, bool EmbeddingGenerationCalled, CacheUsage Usage);
public sealed record CacheEntryPage(int Page, int PageSize, long Total, IReadOnlyList<CachedAnswer> Entries);
public sealed record SemanticCacheStats(long Entries, long Hits, decimal EstimatedStoredGenerationCost);

public interface IExactResponseCache
{
    Task<CachedAnswer?> GetAsync(string key, CancellationToken token);
    Task SetAsync(string key, CachedAnswer answer, TimeSpan ttl, CancellationToken token);
}
public interface ISemanticCacheRepository
{
    Task<long> GetGenerationAsync(string ownerHash, CancellationToken token);
    Task<IReadOnlyList<SemanticCacheCandidate>> SearchAsync(CacheScope scope, EmbeddingProfile profile, float[] vector, int count, CancellationToken token);
    Task<CachedAnswer?> UpsertAsync(CacheScope scope, CachedAnswer answer, float[]? vector, CancellationToken token);
    Task TouchAsync(CacheScope scope, Guid id, CancellationToken token);
    Task<bool> DeleteAsync(string ownerHash, Guid? id, CancellationToken token);
    Task<CacheEntryPage> ListAsync(string ownerHash, int page, int size, CancellationToken token);
    Task<SemanticCacheStats> StatsAsync(string ownerHash, CancellationToken token);
    Task<int> CleanupAsync(int batchSize, CancellationToken token);
}
public interface ICacheKeyGenerator
{
    string OwnerHash(CacheExecutionContext context);
    CacheScope Scope(CacheExecutionContext context, long generation);
    string QuestionHash(string question);
    string ExactKey(CacheScope scope, string question);
}
public interface ICacheEligibilityPolicy
{
    bool CanCacheQuestion(string question, CacheExecutionContext context);
    bool CanCacheResponse(string response, ModelResponse result);
}
public interface ISemanticMatchValidator { bool IsMatch(string question, string candidate, double similarity, double threshold); }
public interface ISemanticCacheService { Task<SemanticCacheResponse> AskAsync(string question, CancellationToken token = default); }
