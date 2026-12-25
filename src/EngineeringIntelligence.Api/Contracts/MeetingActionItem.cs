namespace EngineeringIntelligence.Api.Contracts;

public sealed record MeetingActionItem(
    string Description,
    string? Owner,
    string? DueDate
);
