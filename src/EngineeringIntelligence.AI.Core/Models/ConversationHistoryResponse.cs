namespace EngineeringIntelligence.AI.Core;

public sealed record ConversationHistoryResponse(
    Guid ConversationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastUpdatedAt,
    string? Summary,
    int TotalMessages,
    IReadOnlyList<ConversationMessage> Messages
);
