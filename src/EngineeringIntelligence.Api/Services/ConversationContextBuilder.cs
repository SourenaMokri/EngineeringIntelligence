using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Contracts;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Services;

public sealed class ConversationContextBuilder
    : IConversationContextBuilder
{
    private readonly ConversationMemoryOptions _options;
    private readonly ITokenEstimator _tokenEstimator;

    public ConversationContextBuilder(
        IOptions<ConversationMemoryOptions> options,
        ITokenEstimator tokenEstimator)
    {
        _options = options.Value;
        _tokenEstimator = tokenEstimator;
    }

    public ConversationContext Build(
        Conversation conversation)
    {
        var selectedMessages =
            new List<ConversationMessage>();

        var summary = _options.EnableSummarization
            ? conversation.Summary
            : null;

        var estimatedTokens =
            _tokenEstimator.Estimate(summary);

        if (estimatedTokens > _options.MaxHistoryTokens)
        {
            summary = null;
            estimatedTokens = 0;
        }

        var messages = conversation.Messages;

        var firstAvailableIndex = summary is null
            ? 0
            : conversation.SummarizedMessageCount;

        for (var i = messages.Count - 2;
             i >= firstAvailableIndex;
             i -= 2)
        {
            var userMessage = messages[i];
            var assistantMessage = messages[i + 1];

            var pairTokens =
                _tokenEstimator.Estimate(
                    userMessage.Content)
                + _tokenEstimator.Estimate(
                    assistantMessage.Content);

            if (selectedMessages.Count + 2 >
                _options.MaxHistoryMessages)
            {
                break;
            }

            if (estimatedTokens + pairTokens >
                _options.MaxHistoryTokens)
            {
                break;
            }

            selectedMessages.Insert(0, assistantMessage);
            selectedMessages.Insert(0, userMessage);

            estimatedTokens += pairTokens;
        }

        return new ConversationContext(
            selectedMessages,
            summary,
            estimatedTokens,
            messages.Count - selectedMessages.Count);
    }
}
