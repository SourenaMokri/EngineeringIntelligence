namespace EngineeringIntelligence.Api.Contracts;

public sealed record MeetingSummaryRequest(
    string Transcript,
    string PromptVersion = "v1");