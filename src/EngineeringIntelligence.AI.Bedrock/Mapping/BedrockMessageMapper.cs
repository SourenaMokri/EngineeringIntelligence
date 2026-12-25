using System.Text.Json;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime.Documents;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.AI.Bedrock;

public static class BedrockMessageMapper
{
    public static ConverseRequest ToRequest(ModelRequest request) => new()
    {
        ModelId = request.ModelId,
        System = request.System?.Select(x => new SystemContentBlock { Text = x.Text }).ToList(),
        Messages = request.Messages.Select(ToMessage).ToList(),
        InferenceConfig = new InferenceConfiguration
        {
            MaxTokens = request.InferenceConfig.MaxTokens,
            Temperature = request.InferenceConfig.Temperature
        },
        ToolConfig = request.Tools is null ? null : new ToolConfiguration
        {
            Tools = request.Tools.Select(x => new Tool
            {
                ToolSpec = new ToolSpecification
                {
                    Name = x.Name,
                    Description = x.Description,
                    InputSchema = new ToolInputSchema { Json = BedrockDocumentMapper.ToDocument(x.InputSchema) }
                }
            }).ToList()
        }
    };

    public static ConverseStreamRequest ToStreamRequest(ModelRequest request)
    {
        var mapped = ToRequest(request);
        return new ConverseStreamRequest
        {
            ModelId = mapped.ModelId,
            System = mapped.System,
            Messages = mapped.Messages,
            InferenceConfig = mapped.InferenceConfig
        };
    }

    public static Message ToMessage(ModelMessage message) => new()
    {
        Role = new ConversationRole(message.Role),
        Content = message.Content.Select(x => new ContentBlock
        {
            Text = x.Text,
            ToolUse = x.ToolUse is null ? null : new ToolUseBlock
            {
                ToolUseId = x.ToolUse.ToolUseId,
                Name = x.ToolUse.Name,
                Input = BedrockDocumentMapper.ToDocument(x.ToolUse.Input)
            },
            ToolResult = x.ToolResult is null ? null : new ToolResultBlock
            {
                ToolUseId = x.ToolResult.ToolUseId,
                Content = [new ToolResultContentBlock { Text = x.ToolResult.Text }]
            }
        }).ToList()
    };

    public static ModelResponse FromResponse(ConverseResponse response) => new(
        response.Output?.Message is not { } message ? null : new ModelOutput(new ModelMessage
        {
            Role = message.Role?.Value ?? "assistant",
            Content = (message.Content ?? []).Select(x => new ModelContent
            {
                Text = x.Text,
                ToolUse = x.ToolUse is null ? null : new ModelToolCall(
                    x.ToolUse.ToolUseId, x.ToolUse.Name, BedrockDocumentMapper.ToJson(x.ToolUse.Input))
            }).ToList()
        }),
        response.Usage is not { } usage ? null : new ModelUsage(usage.InputTokens, usage.OutputTokens, usage.TotalTokens),
        response.StopReason?.Value);
}
