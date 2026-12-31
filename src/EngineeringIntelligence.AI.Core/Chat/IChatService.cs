
namespace EngineeringIntelligence.AI.Core;

public interface IChatService
{
    // Existing implementations can continue serving chat without supporting RAG inference settings.
    Task<string> GenerateRagAnswerAsync(
        string systemPrompt,
        string userPrompt,
        int maxOutputTokens,
        float temperature,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This chat service does not support RAG answer generation.");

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
