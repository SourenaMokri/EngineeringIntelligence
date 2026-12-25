using EngineeringIntelligence.AI.Core;
namespace EngineeringIntelligence.Application;

public sealed class AiJob
{
    private readonly object _sync = new();

    private readonly CancellationTokenSource _cancellation = new();

    private AiJobStatus _status = AiJobStatus.Queued;

    private DateTimeOffset? _startedAt;
    private DateTimeOffset? _finishedAt;

    private RoutedChatResponse? _result;
    private string? _error;

    public Guid JobId { get; } = Guid.NewGuid();

    public DateTimeOffset CreatedAt { get; }
        = DateTimeOffset.UtcNow;

    public RoutedChatRequest Request { get; }

    public CancellationToken CancellationToken
        => _cancellation.Token;

    public AiJob(RoutedChatRequest request)
    {
        Request = request;
    }

    public bool TryStart()
    {
        lock (_sync)
        {
            if (_status != AiJobStatus.Queued)
                return false;

            _status = AiJobStatus.Running;
            _startedAt = DateTimeOffset.UtcNow;

            return true;
        }
    }

    public void Complete(RoutedChatResponse result)
    {
        lock (_sync)
        {
            if (_status != AiJobStatus.Running)
                return;

            _result = result;
            _status = AiJobStatus.Completed;
            _finishedAt = DateTimeOffset.UtcNow;
        }
    }

    public void Fail(string error)
    {
        lock (_sync)
        {
            if (_status != AiJobStatus.Running)
                return;

            _error = error;
            _status = AiJobStatus.Failed;
            _finishedAt = DateTimeOffset.UtcNow;
        }
    }

    public async Task<bool> CancelAsync()
    {
        lock (_sync)
        {
            if (_status is not
                (AiJobStatus.Queued or AiJobStatus.Running))
            {
                return false;
            }

            _status = AiJobStatus.Cancelled;
            _finishedAt = DateTimeOffset.UtcNow;
        }

        await _cancellation.CancelAsync();

        return true;
    }

    public RoutedChatResponse? GetResult()
    {
        lock (_sync)
        {
            return _result;
        }
    }

    public AiJobSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return new AiJobSnapshot(
                JobId,
                _status.ToString(),
                CreatedAt,
                _startedAt,
                _finishedAt,
                _startedAt.HasValue && _finishedAt.HasValue
                    ? (_finishedAt.Value - _startedAt.Value)
                        .TotalMilliseconds
                    : null,
                _error);
        }
    }
}
