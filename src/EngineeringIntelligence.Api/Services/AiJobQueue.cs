using System.Threading.Channels;
using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public sealed class AiJobQueue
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
