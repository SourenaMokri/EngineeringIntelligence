using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class ChatAndToolTests
{
    [Fact]
    public async Task Tools_ExecuteOnceAndReturnMatchingIdWithHistory()
    {
        var provider = new FakeModel();
        var chat = CreateChat(provider);
        var history = new[] { new ConversationMessage("user", "I prefer C#", DateTimeOffset.UtcNow),
            new ConversationMessage("assistant", "Understood", DateTimeOffset.UtcNow) };

        var response = await chat.ChatWithToolsAsync("How is payment-service?", history, "historical summary");

        Assert.Equal(2, response.ModelCalls);
        Assert.Single(response.ToolExecutions);
        Assert.True(response.ToolExecutions[0].Success);
        Assert.Equal(2, response.InputTokens);
        Assert.Equal("I prefer C#", provider.Requests[0].Messages[0].Content[0].Text);
        Assert.Contains("historical summary", provider.Requests[0].Messages[2].Content[0].Text);
        var messages = provider.Requests[1].Messages;
        Assert.Equal("assistant", messages[^2].Role);
        Assert.Equal("user", messages[^1].Role);
        Assert.Equal("call-1", messages[^1].Content[0].ToolResult!.ToolUseId);
        Assert.Contains("Degraded", messages[^1].Content[0].ToolResult!.Text);
        Assert.Contains("retrieve fresh data", OperationsChatPrompts.SystemPrompt);
    }

    [Fact]
    public async Task Tools_LoopIsBoundedAndDoesNotExecuteLastRequest()
    {
        var provider = new FakeModel { AlwaysUseTools = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateChat(provider).ChatWithToolsAsync("status"));
        Assert.Equal(5, provider.Requests.Count);
        Assert.Equal(4, provider.Requests[^1].Messages.Count(x => x.Content.Any(c => c.ToolResult is not null)));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"serviceName\":4}")]
    [InlineData("{\"serviceName\":\"payment-service\",\"extra\":true}")]
    [InlineData("{\"serviceName\":\" \"}")]
    [InlineData("[]")]
    public async Task Tools_InvalidArgumentsReturnSafeFailure(string json)
    {
        var (result, execution) = await CreateExecutor().ExecuteAsync(
            new ModelToolCall("id", "get_service_status", JsonSerializer.Deserialize<JsonElement>(json)));
        Assert.False(execution.Success);
        Assert.Equal("id", result.ToolUseId);
        Assert.Contains("Tool execution failed", result.Text);
    }

    [Fact]
    public async Task Tools_CancellationPropagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateExecutor().ExecuteAsync(
            new ModelToolCall("id", "get_service_status", JsonSerializer.SerializeToElement(new { serviceName = "payment-service" })), cancellation.Token));
    }

    internal static ChatService CreateChat(IModelInvoker provider) => new(provider,
        Options.Create(new ChatModelOptions { ChatModel = "model" }), CreateExecutor(), new ChatToolConfiguration(EngineeringToolDefinitions.Create(), OperationsChatPrompts.SystemPrompt), NullLogger<ChatService>.Instance);

    private static EngineeringToolExecutor CreateExecutor() => new(new EngineeringTools(),
        new AiOperationObserver(NullLogger<AiOperationObserver>.Instance, new AiMetrics()), NullLogger<EngineeringToolExecutor>.Instance);

    internal sealed class FakeModel : IModelInvoker
    {
        public List<ModelRequest> Requests { get; } = [];
        public bool AlwaysUseTools { get; init; }
        public Task<ModelResponse> InvokeAsync(ModelRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request with { Messages = request.Messages.ToList() });
            var tools = AlwaysUseTools || Requests.Count % 2 == 1;
            return Task.FromResult(new ModelResponse(new ModelOutput(new ModelMessage
            {
                Role = "assistant",
                Content = tools
                    ? [new ModelContent { ToolUse = new ModelToolCall($"call-{Requests.Count}", "get_service_status",
                        JsonSerializer.SerializeToElement(new { serviceName = "payment-service" })) }]
                    : [new ModelContent { Text = "answer" }]
            }), new ModelUsage(1, 1, 2), tools ? "tool_use" : "end_turn"));
        }
        public IAsyncEnumerable<ChatStreamEvent> StreamAsync(ModelRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
