namespace EngineeringIntelligence.AI.Core;

public sealed record ConversationMessage(
    string Role,
    string Content,
    DateTimeOffset CreatedAt
);
