namespace EngineeringIntelligence.AI.Core;

public sealed record CreateConversationResponse(
    Guid ConversationId,
    DateTimeOffset CreatedAt
);
