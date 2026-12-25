
namespace EngineeringIntelligence.AI.Core;

public interface IConversationSummarizer
{
    Task<string> SummarizeAsync(
        string? previousSummary,
        IReadOnlyList<ConversationMessage> messages,
        CancellationToken cancellationToken = default);
}
