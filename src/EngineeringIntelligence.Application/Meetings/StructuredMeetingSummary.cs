namespace EngineeringIntelligence.Application;

public sealed record StructuredMeetingSummary(
    string Summary,
    List<string> Decisions,
    List<MeetingActionItem> ActionItems,
    List<string> Risks
);
