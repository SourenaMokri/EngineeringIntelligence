using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Contracts;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Services;

public sealed class InMemoryConversationStore
    : IConversationStore
{
    private readonly IMemoryCache _cache;
    private readonly ConversationMemoryOptions _options;

    public InMemoryConversationStore(
        IMemoryCache cache,
        IOptions<ConversationMemoryOptions> options)
    {
        _cache = cache;
        _options = options.Value;
    }

    public Conversation Create()
    {
        var conversation = new Conversation();

        var cacheOptions = new MemoryCacheEntryOptions()
            .SetSlidingExpiration(
                TimeSpan.FromMinutes(
                    _options.ExpirationMinutes));

        _cache.Set(
            GetKey(conversation.Id),
            conversation,
            cacheOptions);

        return conversation;
    }

    public Conversation? Get(Guid conversationId)
    {
        return _cache.Get<Conversation>(
            GetKey(conversationId));
    }

    public void Delete(Guid conversationId)
    {
        _cache.Remove(GetKey(conversationId));
    }

    private static string GetKey(Guid conversationId)
    {
        return $"conversation:{conversationId}";
    }
}
