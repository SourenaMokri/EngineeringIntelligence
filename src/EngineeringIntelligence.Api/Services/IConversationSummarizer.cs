using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public interface IConversationSummarizer
{
    Task<string> SummarizeAsync(
        string? previousSummary,
        IReadOnlyList<ConversationMessage> messages,
        CancellationToken cancellationToken = default);
}
