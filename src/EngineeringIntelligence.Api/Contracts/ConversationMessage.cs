namespace EngineeringIntelligence.Api.Contracts;

public sealed record ConversationMessage(
    string Role,
    string Content,
    DateTimeOffset CreatedAt
);
