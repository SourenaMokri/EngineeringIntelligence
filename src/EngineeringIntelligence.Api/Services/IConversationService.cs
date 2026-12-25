using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public interface IConversationService
{
    CreateConversationResponse Create();

    Task<ConversationChatResponse?> SendMessageAsync(
        Guid conversationId,
        string message,
        CancellationToken cancellationToken = default);

    Task<ConversationHistoryResponse?> GetHistoryAsync(
        Guid conversationId,
        CancellationToken cancellationToken = default);

    void Delete(Guid conversationId);
}
