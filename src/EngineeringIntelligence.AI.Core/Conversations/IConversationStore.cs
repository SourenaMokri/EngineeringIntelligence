
namespace EngineeringIntelligence.AI.Core;

public interface IConversationStore
{
    Conversation Create();

    Conversation? Get(Guid conversationId);

    void Delete(Guid conversationId);
}
