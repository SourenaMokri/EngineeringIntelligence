namespace EngineeringIntelligence.Application;

// Each wave shares the completed response even if infrastructure writes fail. Entries
// disappear once the last waiter leaves; distinct prompts do not grow a lock registry.
public sealed class CacheRequestCoordinator
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Flight> _flights = [];
    private sealed class Flight
    {
        public required Task<SemanticCacheResponse> Task { get; init; }
        public int Waiters;
    }
    public async Task<(SemanticCacheResponse Response, bool Shared)> RunAsync(string key,
        Func<Task<SemanticCacheResponse>> action, CancellationToken token)
    {
        Flight flight;
        bool shared;
        lock (_gate)
        {
            shared = _flights.TryGetValue(key, out flight!);
            if (!shared)
            {
                // Defer execution so application code never runs while holding _gate.
                flight = new Flight { Task = Task.Run(action, CancellationToken.None) };
                _flights.Add(key, flight);
            }
            flight.Waiters++;
        }
        try { return (await flight.Task.WaitAsync(token), shared); }
        finally
        {
            lock (_gate)
            {
                if (--flight.Waiters == 0)
                {
                    if (flight.Task.IsCompleted) _flights.Remove(key);
                    else _ = flight.Task.ContinueWith(_ =>
                    {
                        lock (_gate) { if (flight.Waiters == 0) _flights.Remove(key); }
                    }, TaskScheduler.Default);
                }
            }
        }
    }
}
