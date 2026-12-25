using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public interface IAiJobStore
{
    AiJob Create(RoutedChatRequest request);
    AiJob? Get(Guid jobId);
    bool Remove(Guid jobId);
    int RemoveExpired(TimeSpan retention);
}

public interface IAiJobQueue
{
    bool TryEnqueue(AiJob job);
    IAsyncEnumerable<AiJob> ReadAllAsync(CancellationToken cancellationToken);
}

public sealed class AiJobService(IAiJobStore store, IAiJobQueue queue)
{
    public AiJob? Submit(RoutedChatRequest request)
    {
        var job = store.Create(request);
        if (queue.TryEnqueue(job)) return job;
        store.Remove(job.JobId);
        return null;
    }
}
