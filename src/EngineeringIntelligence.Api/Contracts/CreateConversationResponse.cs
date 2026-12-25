namespace EngineeringIntelligence.Api.Contracts;

public sealed record CreateConversationResponse(
    Guid ConversationId,
    DateTimeOffset CreatedAt
);
