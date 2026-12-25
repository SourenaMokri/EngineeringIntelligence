using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Infrastructure;

public sealed class ChatCacheService(
    IMemoryCache cache,
    IChatService chatService,
    IOptions<ChatModelOptions> options,
    ChatToolConfiguration instructions,
    ILogger<ChatCacheService> logger) : IChatCacheService
{
    private const string CacheVersion = "v1";

    private static readonly TimeSpan CacheDuration =
        TimeSpan.FromMinutes(5);

    public async Task<(string Response, bool Cached)>
        ChatAsync(
            string prompt,
            CancellationToken cancellationToken)
    {
        var cacheKey = GenerateCacheKey(prompt);

        if (cache.TryGetValue<string>(
                cacheKey,
                out var cachedResponse)
            && cachedResponse is not null)
        {
            logger.LogInformation("Chat cache HIT");

            return (cachedResponse, true);
        }

        logger.LogInformation("Chat cache MISS");

        var answer = new StringBuilder();

        bool completed = false;

        await foreach (var item in chatService.StreamChatAsync(
            prompt,
            cancellationToken))
        {
            switch (item.EventType)
            {
                case "delta":
                    answer.Append(item.Text);
                    break;

                case "completed":
                    completed = true;
                    break;

                case "error":
                    logger.LogWarning(
                        "Chat response was not cached because streaming failed. " +
                        "StopReason: {StopReason}",
                        item.StopReason ?? "not provided");

                    throw new InvalidOperationException(
                        "Bedrock returned an incomplete response.");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var response = answer.ToString();

        if (!completed || string.IsNullOrWhiteSpace(response))
        {
            logger.LogWarning(
                "Chat response was not cached. " +
                "Completed: {Completed}, HasContent: {HasContent}",
                completed,
                !string.IsNullOrWhiteSpace(response));

            throw new InvalidOperationException(
                "Cannot cache an incomplete response.");
        }

        cache.Set(
            cacheKey,
            response,
            CacheDuration);

        return (response, false);
    }

    private string GenerateCacheKey(string prompt)
    {
        var input = new
        {
            Version = CacheVersion,
            ModelId = options.Value.ChatModel,
            SystemPrompt = instructions.DefaultSystemInstructions,
            UserPrompt = prompt,
            MaxTokens = 512,
            Temperature = 0.2f
        };

        var json = JsonSerializer.Serialize(input);

        var bytes = Encoding.UTF8.GetBytes(json);

        var hash = SHA256.HashData(bytes);

        return $"chat:{Convert.ToHexString(hash)}";
    }
}
