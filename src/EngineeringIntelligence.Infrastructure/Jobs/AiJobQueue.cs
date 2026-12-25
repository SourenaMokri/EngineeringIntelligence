using System.Threading.Channels;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.Infrastructure;

public sealed class AiJobQueue : IAiJobQueue
{
    private readonly Channel<AiJob> _channel;

    public AiJobQueue(int capacity)
    {
        _channel = Channel.CreateBounded<AiJob>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = false,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
    }

    public bool TryEnqueue(AiJob job)
    {
        return _channel.Writer.TryWrite(job);
    }

    public IAsyncEnumerable<AiJob> ReadAllAsync(
        CancellationToken cancellationToken)
    {
        return _channel.Reader.ReadAllAsync(
            cancellationToken);
    }
}
