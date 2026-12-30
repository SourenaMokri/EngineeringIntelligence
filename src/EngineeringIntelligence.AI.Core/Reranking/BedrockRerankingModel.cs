using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Core;

public sealed class BedrockRerankingModel(
    IModelInvoker invoker,
    IOptions<ChatModelOptions> options) : IRerankingModel
{
    public async Task<string> GenerateAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The existing text invocation contract has no native structured-output option.
        // JSON is requested by the reranking prompt and validated by the reranker.
        var request = ModelRequests.Text(options.Value.ChatModel, systemPrompt, userPrompt,
            maxTokens: 1024, temperature: 0);
        var response = await invoker.InvokeAsync(request, cancellationToken);
        if (response.StopReason != "end_turn")
            throw new InvalidDataException("The model returned an incomplete reranking response.");

        var text = string.Join("\n", (response.Output?.Message.Content ?? [])
            .Where(block => !string.IsNullOrWhiteSpace(block.Text))
            .Select(block => block.Text));
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException("The model returned an empty reranking response.");

        return text;
    }
}
