using System.Text.Json;

namespace EngineeringIntelligence.AI.Core;

public sealed record ModelToolDefinition(string Name, string Description, JsonElement InputSchema);
public sealed record ModelToolCall(string ToolUseId, string Name, JsonElement Input);
public sealed record ModelToolResult(string ToolUseId, string Text);
public sealed record ModelUsage(int? InputTokens, int? OutputTokens, int? TotalTokens);
public sealed record ModelSystemMessage { public string Text { get; init; } = ""; }
public sealed record ModelContent
{
    public string? Text { get; init; }
    public ModelToolCall? ToolUse { get; init; }
    public ModelToolResult? ToolResult { get; init; }
}
public sealed record ModelMessage
{
    public string Role { get; init; } = "user";
    public List<ModelContent> Content { get; init; } = [];
}
public sealed record ModelInferenceOptions
{
    public int? MaxTokens { get; init; }
    public float? Temperature { get; init; }
}
public sealed record ModelRequest
{
    public string ModelId { get; init; } = "";
    public List<ModelSystemMessage>? System { get; init; }
    public List<ModelMessage> Messages { get; init; } = [];
    public IReadOnlyList<ModelToolDefinition>? Tools { get; init; }
    public ModelInferenceOptions InferenceConfig { get; init; } = new();
}
public sealed record ModelOutput(ModelMessage Message);
public sealed record ModelResponse(ModelOutput? Output, ModelUsage? Usage, string? StopReason);

public interface IModelInvoker
{
    Task<ModelResponse> InvokeAsync(ModelRequest request, CancellationToken cancellationToken = default);
    IAsyncEnumerable<ChatStreamEvent> StreamAsync(ModelRequest request, CancellationToken cancellationToken = default);
}

public interface IModelInvokerRegistry
{
    IModelInvoker GetInvoker(string modelName);
}

public interface IToolExecutor
{
    Task<(ModelToolResult Result, ToolExecution Execution)> ExecuteAsync(
        ModelToolCall toolUse, CancellationToken cancellationToken = default, bool simulated = true);
}

// Bound from the existing Bedrock section by the API composition root.
public sealed class ChatModelOptions
{
    public string ChatModel { get; set; } = "";
}

public enum AiProviderFailure { Throttled, Validation, AccessDenied, Unavailable, Rejected, InvalidResponse }

public sealed class AiProviderException(AiProviderFailure failure, Exception innerException)
    : Exception("The AI provider could not complete the operation.", innerException)
{
    public AiProviderFailure Failure { get; } = failure;
}
