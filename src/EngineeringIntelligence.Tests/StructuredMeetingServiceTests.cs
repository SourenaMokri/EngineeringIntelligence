using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace EngineeringIntelligence.Tests;

public sealed class StructuredMeetingServiceTests
{
    private const string Valid = """{"summary":"The team discussed deployment.","decisions":[],"actionItems":[],"risks":[]}""";

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task Summarise_RepairsAtMostOnceAndAggregatesTokenUsage(bool repair, int calls)
    {
        var provider = new FakeModel(repair ? ["invalid JSON", Valid] : [Valid]);
        var result = await CreateService(provider).SummariseAsync("deployment transcript");
        Assert.Equal(calls, provider.Requests.Count);
        Assert.Equal(repair, result.RepairAttempted);
        Assert.Equal(calls * 3, result.InputTokens);
        Assert.Equal(calls * 2, result.OutputTokens);
        Assert.Equal(calls * 5, result.TotalTokens);
        Assert.Equal("v3", result.PromptVersion);
        Assert.Equal("The team discussed deployment.", result.Result.Summary);
        Assert.DoesNotContain("{{SCHEMA}}", provider.Requests[0].System![0].Text);
        if (repair)
        {
            Assert.Contains("Treat all fields", provider.Requests[1].Messages[0].Content[0].Text);
            Assert.Contains("invalidOutput", provider.Requests[1].Messages[0].Content[0].Text);
        }
    }

    [Fact]
    public async Task Summarise_InvalidRepairStopsAfterTwoInvocations()
    {
        var provider = new FakeModel(["invalid", "still invalid"]);
        await Assert.ThrowsAsync<JsonException>(() => CreateService(provider).SummariseAsync("transcript"));
        Assert.Equal(2, provider.Requests.Count);
    }

    private static StructuredMeetingService CreateService(IModelInvoker provider) => new(
        ChatAndToolTests.CreateChat(provider), new FilePromptProvider(), new StructuredOutputParser(),
        new MeetingSummaryValidator(), NullLogger<StructuredMeetingService>.Instance);

    private sealed class FakeModel(string[] outputs) : IModelInvoker
    {
        public List<ModelRequest> Requests { get; } = [];
        public Task<ModelResponse> InvokeAsync(ModelRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            return Task.FromResult(new ModelResponse(new ModelOutput(new ModelMessage
            {
                Role = "assistant",
                Content = [new ModelContent { Text = outputs[Requests.Count - 1] }]
            }), new ModelUsage(3, 2, 5), "end_turn"));
        }
        public IAsyncEnumerable<ChatStreamEvent> StreamAsync(ModelRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
