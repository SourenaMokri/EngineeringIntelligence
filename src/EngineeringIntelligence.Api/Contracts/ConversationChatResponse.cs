namespace EngineeringIntelligence.Api.Contracts;

public sealed record ConversationChatResponse(
    Guid ConversationId,
    string Answer,
    string ModelId,
    int ModelCalls,
    int InputTokens,
    int OutputTokens,
    long DurationMs,
    int TotalMessages,
    int HistoryMessagesUsed,
    int EstimatedHistoryTokens,
    bool SummaryUsed,
    IReadOnlyList<ToolExecution> ToolExecutions
);
