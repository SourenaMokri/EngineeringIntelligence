namespace EngineeringIntelligence.Api.Services;

public sealed record PromptTemplate(
    string SystemPrompt,
    string UserPrompt,
    string Version);

public interface IPromptProvider
{
    Task<string> GetStructuredMeetingSystemPromptAsync(
        string schema,
        CancellationToken cancellationToken = default);

    Task<PromptTemplate> GetMeetingSummaryPromptAsync(
        string transcript,
        string version,
        CancellationToken cancellationToken = default);
}
