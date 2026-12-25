
namespace EngineeringIntelligence.AI.Core;

public interface IChatService
{
    Task<ToolChatResponse> ChatWithToolsAsync(
        string userPrompt,
        IReadOnlyList<ConversationMessage> history,
        string? conversationSummary,
        CancellationToken cancellationToken = default);

    Task<ToolChatResponse> ChatWithToolsAsync(
        string userPrompt,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ChatStreamEvent> StreamChatAsync(
        string userPrompt, CancellationToken cancellationToken = default);

    IAsyncEnumerable<ChatStreamEvent> StreamChatAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken = default);

    Task<ChatResponse> ChatAsync(
        string prompt,
        CancellationToken cancellationToken = default);

    Task<ChatResponse> ChatAsync(
       string? systemPrompt,
       string userPrompt,
       CancellationToken cancellationToken = default);
}
