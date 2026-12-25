using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public interface IConversationStore
{
    Conversation Create();

    Conversation? Get(Guid conversationId);

    void Delete(Guid conversationId);
}
