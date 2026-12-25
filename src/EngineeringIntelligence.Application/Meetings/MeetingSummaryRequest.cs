namespace EngineeringIntelligence.Application;

public sealed record MeetingSummaryRequest(
    string Transcript,
    string PromptVersion = "v1");
