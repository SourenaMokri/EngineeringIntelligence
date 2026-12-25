using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public sealed class MeetingSummaryService(
    IPromptProvider promptProvider,
    IBedrockChatService chatService,
    ILogger<MeetingSummaryService> logger)
    : IMeetingSummaryService
{
    public async Task<MeetingSummaryResponse> SummariseAsync(
        MeetingSummaryRequest request,
        CancellationToken cancellationToken = default)
    {
        var prompt = await promptProvider
            .GetMeetingSummaryPromptAsync(
                request.Transcript,
                request.PromptVersion,
                cancellationToken);

        logger.LogInformation(
            "Generating meeting summary using prompt {Version}",
            prompt.Version);

        var result = await chatService.ChatAsync(
            prompt.SystemPrompt,
            prompt.UserPrompt,
            cancellationToken);

        logger.LogInformation(
            """
            Meeting summary generated.
            PromptVersion={PromptVersion},
            Model={ModelId},
            InputTokens={InputTokens},
            OutputTokens={OutputTokens},
            LatencyMs={LatencyMs}
            """,
            prompt.Version,
            result.ModelId,
            result.InputTokens,
            result.OutputTokens,
            result.LatencyMs);

        return new MeetingSummaryResponse(
            result.Response,
            prompt.Version,
            result.ModelId,
            result.InputTokens,
            result.OutputTokens,
            result.TotalTokens,
            result.LatencyMs,
            result.StopReason);
    }
}