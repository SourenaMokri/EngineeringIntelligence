namespace EngineeringIntelligence.Application;

public sealed record MeetingActionItem(
    string Description,
    string? Owner,
    string? DueDate
);
