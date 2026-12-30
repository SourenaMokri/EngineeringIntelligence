using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class CacheKeyGenerator(IContentHashService hashes, IOptions<SemanticCacheOptions> options) : ICacheKeyGenerator
{
    public string OwnerHash(CacheExecutionContext context) => Hash(new
    {
        options.Value.CacheNamespace,
        context.Identity.TenantId,
        context.Identity.UserId
    });
    public CacheScope Scope(CacheExecutionContext context, long generation) => new(OwnerHash(context), Hash(new
    {
        Owner = OwnerHash(context),
        context.Identity.PermissionVersion,
        context.Embedding,
        context.ModelId,
        context.PromptVersion,
        PromptHash = hashes.CalculateHash(context.SystemPrompt),
        context.MaxTokens,
        context.Temperature,
        context.Language,
        context.UseCase,
        options.Value.CacheVersion,
        options.Value.SimilarityThreshold,
        options.Value.MaxQuestionLength,
        options.Value.MaxResponseLength,
        PolicyVersion = "engineering-knowledge-cache-v1",
        Generation = generation
    }), generation);
    // Preserve case, whitespace and punctuation: exact means the same provider input.
    public string QuestionHash(string question) => hashes.CalculateHash(question);
    public string ExactKey(CacheScope scope, string question) => $"{options.Value.CacheNamespace}:response:{scope.ScopeHash}:{QuestionHash(question)}";
    private string Hash<T>(T value) => hashes.CalculateHash(JsonSerializer.Serialize(value));
}
