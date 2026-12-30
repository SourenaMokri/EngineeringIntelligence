using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Infrastructure;

public sealed class CacheContextResolver(ICacheIdentityContext identity, ISemanticCachePromptProvider prompts,
    IEmbeddingVersionResolver versions, IOptions<ChatModelOptions> model, IOptions<SemanticCacheOptions> options,
    CacheInfrastructureGuard guard) : ICacheContextResolver
{
    public async Task<CacheExecutionContext> ResolveAsync(CancellationToken token)
    {
        var prompt = await prompts.GetAsync(token);
        var profile = new EmbeddingProfile(Guid.Empty, "unavailable", "unavailable", 0, false);
        if (options.Value.Enabled)
        {
            var resolved = await guard.RunAsync("embedding.context", ct => versions.GetActiveAsync(ct), token);
            if (resolved.Success) profile = resolved.Value!;
        }
        return new(identity.Identity, model.Value.ChatModel, prompt.Prompt, prompt.Version, profile);
    }
}
