using System.Reflection;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class AiJobCleanupWorkerTests
{
    [Fact]
    public async Task ExecuteAsync_CancellationCompletesTimerLoopWithoutException()
    {
        using var worker = new AiJobCleanupWorker(
            new AiJobStore(),
            Options.Create(new AiJobOptions()),
            NullLogger<AiJobCleanupWorker>.Instance);

        using var stopping = new CancellationTokenSource();
        // Invoke the protected loop directly so cancellation happens while its timer
        // is awaiting, rather than before .NET 10 schedules the background service.
        var execute = typeof(AiJobCleanupWorker).GetMethod("ExecuteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var task = (Task)execute.Invoke(worker, [stopping.Token])!;
        Assert.False(task.IsCompleted);
        await stopping.CancelAsync();

        await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(task.IsCompletedSuccessfully);
    }
}
