namespace EngineeringIntelligence.AI.Core;

public sealed record ConversationContext(
    IReadOnlyList<ConversationMessage> Messages,
    string? Summary,
    int EstimatedTokens,
    int ExcludedMessageCount
);
