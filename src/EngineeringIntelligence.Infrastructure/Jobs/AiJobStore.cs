using System.Collections.Concurrent;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Infrastructure;

public sealed class AiJobStore : IAiJobStore
{
    private readonly ConcurrentDictionary<Guid, AiJob> _jobs
        = new();

    public AiJob Create(RoutedChatRequest request)
    {
        var job = new AiJob(request);

        if (!_jobs.TryAdd(job.JobId, job))
        {
            throw new InvalidOperationException(
                "Unable to create AI job.");
        }

        return job;
    }

    public AiJob? Get(Guid jobId)
    {
        return _jobs.TryGetValue(jobId, out var job)
            ? job
            : null;
    }

    public bool Remove(Guid jobId)
    {
        return _jobs.TryRemove(jobId, out _);
    }

    public int RemoveExpired(TimeSpan retention)
    {
        var cutoff = DateTimeOffset.UtcNow - retention;

        var removed = 0;

        foreach (var pair in _jobs)
        {
            var snapshot = pair.Value.GetSnapshot();

            if (snapshot.FinishedAt is { } finishedAt &&
                finishedAt < cutoff &&
                _jobs.TryRemove(pair.Key, out _))
            {
                removed++;
            }
        }

        return removed;
    }
}
