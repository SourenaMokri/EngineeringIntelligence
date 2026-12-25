namespace EngineeringIntelligence.Application;

public sealed record StructuredMeetingResponse(
    StructuredMeetingSummary Result,
    string ModelId,
    string PromptVersion,
    int InputTokens,
    int OutputTokens,
    int TotalTokens,
    long LatencyMs,
    bool RepairAttempted
);
