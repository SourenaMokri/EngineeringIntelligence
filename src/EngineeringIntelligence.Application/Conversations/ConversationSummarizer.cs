using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class ConversationSummarizer
    : IConversationSummarizer
{
    private readonly IModelInvoker _resilientInvoker;
    private readonly ConversationMemoryOptions _options;
    private readonly string _modelId;

    public ConversationSummarizer(
        IModelInvoker resilientInvoker,
        IOptions<ConversationMemoryOptions> options,
        IOptions<ChatModelOptions> modelOptions)
    {
        _resilientInvoker = resilientInvoker;
        _options = options.Value;

        _modelId = modelOptions.Value.ChatModel;
    }

    public async Task<string> SummarizeAsync(
        string? previousSummary,
        IReadOnlyList<ConversationMessage> messages,
        CancellationToken cancellationToken = default)
    {
        var request = ModelRequests.Text(_modelId, ConversationSummaryPrompts.System,
            ConversationSummaryPrompts.User(previousSummary, messages, _options.MaxSummaryCharacters),
            maxTokens: 400, temperature: 0.1f);

        var response = await _resilientInvoker.InvokeAsync(
            request,
            cancellationToken);

        var summary = string.Join(
            " ",
            (response.Output?.Message.Content ?? throw new InvalidOperationException("The model returned no message content."))
                .Where(block =>
                    !string.IsNullOrWhiteSpace(block.Text))
                .Select(block => block.Text))
            .Trim();

        if (string.IsNullOrWhiteSpace(summary))
        {
            throw new InvalidOperationException(
                "Bedrock returned an empty summary.");
        }

        return summary.Length <= _options.MaxSummaryCharacters
            ? summary
            : summary[.._options.MaxSummaryCharacters];
    }
}
