using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Tests;

public sealed class AiJobTests
{
    [Fact]
    public void TryStart_OnlyOneConcurrentCallerSucceeds()
    {
        var job = CreateJob();
        var starts = 0;

        Parallel.For(0, 20, _ =>
        {
            if (job.TryStart())
                Interlocked.Increment(ref starts);
        });

        Assert.Equal(1, starts);
        Assert.Equal("Running", job.GetSnapshot().Status);
        Assert.NotNull(job.GetSnapshot().StartedAt);
    }

    [Fact]
    public async Task Complete_PreservesResultAndTerminalState()
    {
        var job = CreateJob();
        var result = new RoutedChatResponse(
            "answer", "model", "model", RequestComplexity.Low,
            RoutingStrategy.Balanced, false, "reason", 1, true);
        Assert.True(job.TryStart());

        job.Complete(result);
        job.Fail("late failure");

        Assert.False(await job.CancelAsync());
        Assert.False(job.TryStart());
        Assert.Same(result, job.GetResult());
        var snapshot = job.GetSnapshot();
        Assert.Equal("Completed", snapshot.Status);
        Assert.NotNull(snapshot.FinishedAt);
        Assert.True(snapshot.DurationMs >= 0);
        Assert.Null(snapshot.Error);
    }

    [Fact]
    public void Fail_RecordsErrorAndIgnoresLaterFailures()
    {
        var job = CreateJob();
        job.Fail("before start");
        Assert.Equal("Queued", job.GetSnapshot().Status);
        Assert.True(job.TryStart());

        job.Fail("failure");
        job.Fail("late failure");

        var snapshot = job.GetSnapshot();
        Assert.Equal("Failed", snapshot.Status);
        Assert.Equal("failure", snapshot.Error);
        Assert.NotNull(snapshot.FinishedAt);
        Assert.Null(job.GetResult());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelAsync_CancelsQueuedOrRunningJob(bool start)
    {
        var job = CreateJob();
        if (start)
            Assert.True(job.TryStart());

        Assert.True(await job.CancelAsync());
        Assert.True(job.CancellationToken.IsCancellationRequested);
        Assert.False(await job.CancelAsync());
        Assert.False(job.TryStart());
        job.Fail("late failure");

        var snapshot = job.GetSnapshot();
        Assert.Equal("Cancelled", snapshot.Status);
        Assert.NotNull(snapshot.FinishedAt);
        Assert.Equal(start, snapshot.DurationMs.HasValue);
        Assert.Null(snapshot.Error);
    }

    private static AiJob CreateJob() => new(new RoutedChatRequest
    {
        Message = "Hello"
    });
}
