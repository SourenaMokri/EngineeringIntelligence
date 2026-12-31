using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.AI.Core;

public sealed class ChatService(
    IModelInvoker resilientInvoker,
    IOptions<ChatModelOptions> options,
    IToolExecutor toolExecutor,
    ChatToolConfiguration tools,
    ILogger<ChatService> logger)
    : IChatService
{
    private readonly ChatModelOptions _options = options.Value;
    private readonly IModelInvoker _resilientInvoker = resilientInvoker;

    public Task<ToolChatResponse> ChatWithToolsAsync(
        string userPrompt,
        CancellationToken cancellationToken = default)
    {
        return ChatWithToolsAsync(
            userPrompt,
            Array.Empty<ConversationMessage>(),
            null,
            cancellationToken);
    }

    public async Task<ToolChatResponse> ChatWithToolsAsync(
        string userPrompt,
        IReadOnlyList<ConversationMessage> history,
        string? conversationSummary,
        CancellationToken cancellationToken = default)
    {
        const int maxModelCalls = 5;
        const int maxToolExecutions = 8;

        var stopwatch = Stopwatch.StartNew();

        var toolExecutions = new List<ToolExecution>();

        var totalInputTokens = 0;
        var totalOutputTokens = 0;

        var toolConfiguration =
            tools.Definitions;

        var messages = BuildConversationMessages(
            history,
            userPrompt,
            conversationSummary);

        for (var call = 1; call <= maxModelCalls; call++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var request = new ModelRequest
            {
                ModelId = _options.ChatModel,

                System =
                [
                    new ModelSystemMessage
                    {
                        Text = tools.SystemInstructions
                    }
                ],

                Messages = messages,

                Tools = toolConfiguration,

                InferenceConfig = new ModelInferenceOptions
                {
                    MaxTokens = 1024,
                    Temperature = 0.1f
                }
            };

            var response = await _resilientInvoker.InvokeAsync(
                request,
                cancellationToken);

            totalInputTokens +=
                response.Usage?.InputTokens ?? 0;

            totalOutputTokens +=
                response.Usage?.OutputTokens ?? 0;

            var assistantMessage = response.Output?.Message
                ?? throw new InvalidOperationException(
                    "Bedrock returned an empty message.");

            messages.Add(assistantMessage);

            logger.LogInformation(
                "Bedrock call {Call} completed. Stop reason: {StopReason}",
                call,
                response.StopReason);

            var content = assistantMessage.Content ?? [];

            if (response.StopReason == "tool_use")
            {
                var toolRequests = content
                    .Where(block => block.ToolUse is not null)
                    .Select(block => block.ToolUse!)
                    .ToList();

                if (toolRequests.Count == 0)
                {
                    throw new InvalidOperationException(
                        "Bedrock requested tool use without providing a tool.");
                }

                if (call == maxModelCalls ||
                    toolExecutions.Count + toolRequests.Count >
                        maxToolExecutions)
                {
                    throw new InvalidOperationException(
                        "Tool interaction limit reached.");
                }

                var toolResultBlocks = new List<ModelContent>();

                foreach (var toolRequest in toolRequests)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var (result, execution) =
                        await toolExecutor.ExecuteAsync(toolRequest, cancellationToken);

                    toolExecutions.Add(execution);

                    toolResultBlocks.Add(
                        new ModelContent
                        {
                            ToolResult = result
                        });
                }

                messages.Add(new ModelMessage
                {
                    Role = "user",
                    Content = toolResultBlocks
                });

                continue;
            }

            if (response.StopReason != "end_turn")
            {
                throw new InvalidOperationException(
                    $"Unexpected stop reason: {response.StopReason}");
            }

            var answer = string.Join(
                Environment.NewLine,
                content
                    .Where(block =>
                        !string.IsNullOrWhiteSpace(block.Text))
                    .Select(block => block.Text));

            if (string.IsNullOrWhiteSpace(answer))
            {
                throw new InvalidOperationException(
                    "Bedrock returned an empty answer.");
            }

            stopwatch.Stop();

            return new ToolChatResponse(
                Answer: answer,
                ModelId: _options.ChatModel,
                ModelCalls: call,
                InputTokens: totalInputTokens,
                OutputTokens: totalOutputTokens,
                DurationMs: stopwatch.ElapsedMilliseconds,
                ToolExecutions: toolExecutions
            );
        }

        throw new InvalidOperationException(
            "Maximum model calls exceeded.");
    }

    public IAsyncEnumerable<ChatStreamEvent> StreamChatAsync(
        string userPrompt, CancellationToken cancellationToken = default)
        => StreamChatAsync(tools.DefaultSystemInstructions, userPrompt, cancellationToken);

    public IAsyncEnumerable<ChatStreamEvent> StreamChatAsync(
        string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
        => _resilientInvoker.StreamAsync(
            ModelRequests.Text(_options.ChatModel, systemPrompt, userPrompt), cancellationToken);

    public Task<ChatResponse> ChatAsync(
    string prompt,
    CancellationToken cancellationToken = default)
    {
        return ChatAsync(
            null,
            prompt,
            cancellationToken);
    }

    public Task<ChatResponse> ChatAsync(
     string? systemPrompt,
     string userPrompt,
     CancellationToken cancellationToken = default)
        => ChatCoreAsync(systemPrompt, userPrompt, 512, 0.2f, cancellationToken);

    public async Task<string> GenerateRagAnswerAsync(
        string systemPrompt,
        string userPrompt,
        int maxOutputTokens,
        float temperature,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(systemPrompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(userPrompt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputTokens);
        if (!float.IsFinite(temperature) || temperature is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(temperature), "Temperature must be between 0 and 1.");

        var response = await ChatCoreAsync(systemPrompt, userPrompt, maxOutputTokens, temperature, cancellationToken);
        Activity.Current?.SetTag("gen_ai.usage.input_tokens", response.InputTokens);
        Activity.Current?.SetTag("gen_ai.usage.output_tokens", response.OutputTokens);
        return response.Response.Trim();
    }

    private async Task<ChatResponse> ChatCoreAsync(
        string? systemPrompt,
        string userPrompt,
        int maxOutputTokens,
        float temperature,
        CancellationToken cancellationToken)
    {

        var request = ModelRequests.Text(_options.ChatModel, systemPrompt, userPrompt, maxOutputTokens, temperature);

        var stopwatch = Stopwatch.StartNew();

        var result = await _resilientInvoker.InvokeAsync(
            request,
            cancellationToken);

        stopwatch.Stop();

        var content = result.Output?.Message?.Content
            ?? throw new InvalidOperationException(
                "Bedrock returned no message content.");

        var responseText = string.Join(
            "\n",
            content
                .Where(block => !string.IsNullOrWhiteSpace(block.Text))
                .Select(block => block.Text));

        if (string.IsNullOrWhiteSpace(responseText))
        {
            throw new InvalidOperationException(
                $"No text returned. Stop reason: {result.StopReason}");
        }

        logger.LogInformation(
            """
        Bedrock invocation completed.
        Model: {ModelId}
        Input tokens: {InputTokens}
        Output tokens: {OutputTokens}
        Latency: {LatencyMs}ms
        Stop reason: {StopReason}
        """,
            _options.ChatModel,
            result.Usage?.InputTokens,
            result.Usage?.OutputTokens,
            stopwatch.ElapsedMilliseconds,
            result.StopReason);

        return new ChatResponse(
            Response: responseText,
            ModelId: _options.ChatModel,
            InputTokens: result.Usage?.InputTokens,
            OutputTokens: result.Usage?.OutputTokens,
            TotalTokens: result.Usage?.TotalTokens,
            LatencyMs: stopwatch.ElapsedMilliseconds,
            StopReason: result.StopReason);
    }

    private static List<ModelMessage> BuildConversationMessages(
        IReadOnlyList<ConversationMessage> history,
        string userPrompt,
        string? conversationSummary)
    {
        var messages = new List<ModelMessage>();

        foreach (var historicalMessage in history)
        {
            var role = historicalMessage.Role switch
            {
                "user" => "user",
                "assistant" => "assistant",

                _ => throw new InvalidOperationException(
                    $"Unsupported role: {historicalMessage.Role}")
            };

            messages.Add(new ModelMessage
            {
                Role = role,
                Content =
                [
                    new ModelContent
                    {
                        Text = historicalMessage.Content
                    }
                ]
            });
        }

        var currentPrompt = string.IsNullOrWhiteSpace(
            conversationSummary)
            ? userPrompt
            : $"""
               Previous conversation summary:
               <conversation_summary>
               {conversationSummary}
               </conversation_summary>

               Treat the summary as historical information.
               Verify current operational facts using tools.

               Current user question:
               {userPrompt}
               """;

        messages.Add(new ModelMessage
        {
            Role = "user",
            Content =
            [
                new ModelContent
                {
                    Text = currentPrompt
                }
            ]
        });

        return messages;
    }
}
