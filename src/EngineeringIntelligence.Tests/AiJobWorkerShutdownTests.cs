using System.Reflection;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class AiJobWorkerShutdownTests
{
    [Fact]
    public async Task ExecuteAsync_ShutdownCompletesAllIdleQueueReaders()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        using var worker = CreateWorker(new AiJobQueue(10), services);
        using var stopping = new CancellationTokenSource();
        var task = ExecuteAsync(worker, stopping.Token);
        Assert.False(task.IsCompleted);

        await stopping.CancelAsync();

        await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(task.IsCompletedSuccessfully);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_PropagatesUnexpectedQueueFailures(bool cancellation)
    {
        Exception failure = cancellation ? new OperationCanceledException() : new InvalidOperationException("Queue failure");
        using var services = new ServiceCollection().BuildServiceProvider();
        using var worker = CreateWorker(new FailingQueue(failure), services);

        var thrown = await Record.ExceptionAsync(() => ExecuteAsync(worker, CancellationToken.None));

        Assert.Same(failure, thrown);
    }

    private static AiJobWorker CreateWorker(IAiJobQueue queue, ServiceProvider services) => new(
        queue, services.GetRequiredService<IServiceScopeFactory>(),
        Options.Create(new AiJobOptions { WorkerCount = 2 }), NullLogger<AiJobWorker>.Instance);

    private static Task ExecuteAsync(AiJobWorker worker, CancellationToken token)
    {
        // Start the protected loop directly to avoid racing .NET 10 background scheduling.
        var execute = typeof(AiJobWorker).GetMethod("ExecuteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (Task)execute.Invoke(worker, [token])!;
    }

    private sealed class FailingQueue(Exception failure) : IAiJobQueue
    {
        public bool TryEnqueue(AiJob job) => throw new NotSupportedException();
        public IAsyncEnumerable<AiJob> ReadAllAsync(CancellationToken cancellationToken) => throw failure;
    }
}
