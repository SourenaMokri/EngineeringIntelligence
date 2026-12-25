
namespace EngineeringIntelligence.AI.Core;

public interface IConversationContextBuilder
{
    ConversationContext Build(
        Conversation conversation);
}
