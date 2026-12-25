using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public interface IConversationContextBuilder
{
    ConversationContext Build(
        Conversation conversation);
}
