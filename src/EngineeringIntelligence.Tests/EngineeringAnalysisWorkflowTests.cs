using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Tests;

public sealed class EngineeringAnalysisWorkflowTests
{
    [Theory]
    [InlineData(AnalysisMode.Single, 1)]
    [InlineData(AnalysisMode.Chained, 2)]
    [InlineData(AnalysisMode.Parallel, 4)]
    public async Task ExecuteAsync_ReturnsExpectedStagesAndReport(AnalysisMode mode, int calls)
    {
        var chat = new TestChatService((system, _, _) => Task.FromResult(Response(
            system == EngineeringAnalysisPrompts.ExtractFacts ? "facts" :
            system == EngineeringAnalysisPrompts.AnalyseRisks ? "risks" :
            system == EngineeringAnalysisPrompts.ExtractActions ? "actions" : "report")));

        var result = await new EngineeringAnalysisWorkflow(chat).ExecuteAsync(
            new EngineeringAnalysisRequest("transcript", mode));

        Assert.NotEqual(Guid.Empty, result.WorkflowId);
        Assert.Equal(mode, result.Mode);
        Assert.Equal("report", result.Report);
        Assert.Equal(calls, result.ModelCalls);
        Assert.Equal(calls, chat.Calls.Count);
        Assert.Equal("GenerateReport", result.Stages[^1].Stage);
        Assert.True(result.TotalDurationMs >= 0);
        Assert.Equal("transcript", chat.Calls[0].Input);
        if (mode == AnalysisMode.Chained)
            Assert.Equal("facts", chat.Calls[1].Input);
        if (mode == AnalysisMode.Parallel)
        {
            Assert.Equal(new[] { "ExtractFacts", "AnalyseRisks", "ExtractActions", "GenerateReport" },
                result.Stages.Select(x => x.Stage));
            Assert.Equal("facts", chat.Calls[1].Input);
            Assert.Equal("facts", chat.Calls[2].Input);
            Assert.Contains("facts", chat.Calls[3].Input);
            Assert.Contains("risks", chat.Calls[3].Input);
            Assert.Contains("actions", chat.Calls[3].Input);
        }
    }

    [Fact]
    public async Task ExecuteAsync_Parallel_StartsRisksAndActionsBeforeReport()
    {
        var risksStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var actionsStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reportStarted = false;
        var chat = new TestChatService(async (system, _, ct) =>
        {
            if (system == EngineeringAnalysisPrompts.ExtractFacts)
                return Response("facts");
            if (system == EngineeringAnalysisPrompts.GenerateReport)
            {
                reportStarted = true;
                return Response("report");
            }

            if (system == EngineeringAnalysisPrompts.AnalyseRisks)
                risksStarted.SetResult();
            else
                actionsStarted.SetResult();
            await release.Task.WaitAsync(ct);
            return Response("analysis");
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var workflow = new EngineeringAnalysisWorkflow(chat).ExecuteAsync(
            new EngineeringAnalysisRequest("transcript"), timeout.Token);
        try
        {
            await Task.WhenAll(risksStarted.Task, actionsStarted.Task).WaitAsync(timeout.Token);
            Assert.False(reportStarted);
            Assert.False(workflow.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal("report", (await workflow).Report);
    }

    [Fact]
    public async Task ExecuteAsync_EmptyStage_StopsWorkflow()
    {
        var chat = new TestChatService((_, _, _) => Task.FromResult(Response(" ")));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new EngineeringAnalysisWorkflow(chat).ExecuteAsync(new EngineeringAnalysisRequest("transcript")));

        Assert.Contains("ExtractFacts", exception.Message);
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task ExecuteAsync_Cancellation_PropagatesToChatService()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var chat = new TestChatService((_, _, ct) =>
        {
            Assert.Equal(cancellation.Token, ct);
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Response("unreachable"));
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new EngineeringAnalysisWorkflow(chat).ExecuteAsync(
                new EngineeringAnalysisRequest("transcript"), cancellation.Token));
        Assert.Single(chat.Calls);
    }

    [Fact]
    public async Task ExecuteAsync_InvalidMode_DoesNotCallModel()
    {
        var chat = new TestChatService((_, _, _) => Task.FromResult(Response("unreachable")));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            new EngineeringAnalysisWorkflow(chat).ExecuteAsync(
                new EngineeringAnalysisRequest("transcript", (AnalysisMode)99)));
        Assert.Empty(chat.Calls);
    }

    private static ChatResponse Response(string text) => new(text, "test-model", 1, 1, 2, 0, "end_turn");

    private sealed class TestChatService(
        Func<string?, string, CancellationToken, Task<ChatResponse>> execute) : IChatService
    {
        public List<(string? System, string Input)> Calls { get; } = [];

        public Task<ChatResponse> ChatAsync(string? systemPrompt, string userPrompt,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((systemPrompt, userPrompt));
            return execute(systemPrompt, userPrompt, cancellationToken);
        }

        public Task<ChatResponse> ChatAsync(string prompt, CancellationToken cancellationToken = default) =>
            ChatAsync(null, prompt, cancellationToken);

        public Task<ToolChatResponse> ChatWithToolsAsync(string userPrompt,
            IReadOnlyList<ConversationMessage> history, string? conversationSummary,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ToolChatResponse> ChatWithToolsAsync(string userPrompt,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IAsyncEnumerable<ChatStreamEvent> StreamChatAsync(string userPrompt, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IAsyncEnumerable<ChatStreamEvent> StreamChatAsync(string systemPrompt, string userPrompt,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
