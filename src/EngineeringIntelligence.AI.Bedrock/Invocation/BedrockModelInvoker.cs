using System.Runtime.CompilerServices;
using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.AI.Bedrock;

public sealed class BedrockModelInvoker(
    IResilientBedrockInvoker invoker,
    IAmazonBedrockRuntime client,
    StreamingModelExecutor streamingExecutor) : IModelInvoker
{
    public async Task<ModelResponse> InvokeAsync(ModelRequest request, CancellationToken cancellationToken = default)
    {
        ModelRequestValidator.Validate(request);
        return BedrockMessageMapper.FromResponse(await invoker.ConverseAsync(
            BedrockMessageMapper.ToRequest(request), cancellationToken));
    }

    public IAsyncEnumerable<ChatStreamEvent> StreamAsync(ModelRequest request, CancellationToken cancellationToken = default)
        => streamingExecutor.ExecuteAsync(request, ExecuteStreamAsync, cancellationToken);

    private async IAsyncEnumerable<ChatStreamEvent> ExecuteStreamAsync(
        ModelRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await OpenStreamAsync(request, cancellationToken);
        using var stream = response.Stream;
        var hasContent = false;
        string? stopReason = null;
        // Never replay a stream, including after a delta has reached the caller.
        await using var enumerator = stream.WithCancellation(cancellationToken).GetAsyncEnumerator();
        while (await MoveNextAsync(async () => await enumerator.MoveNextAsync()))
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (enumerator.Current)
            {
                case ContentBlockDeltaEvent delta when !string.IsNullOrEmpty(delta.Delta?.Text):
                    hasContent |= !string.IsNullOrWhiteSpace(delta.Delta.Text);
                    yield return new ChatStreamEvent("delta", Text: delta.Delta.Text);
                    break;
                case MessageStopEvent stop:
                    stopReason = stop.StopReason?.Value;
                    yield return new ChatStreamEvent("stop", StopReason: stopReason);
                    break;
                case ConverseStreamMetadataEvent metadata:
                    yield return new ChatStreamEvent("usage", InputTokens: metadata.Usage?.InputTokens,
                        OutputTokens: metadata.Usage?.OutputTokens);
                    break;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        yield return stopReason == "end_turn" && hasContent
            ? new ChatStreamEvent("completed")
            : new ChatStreamEvent("error", Text: "The model returned an incomplete response.", StopReason: stopReason);
    }

    private async Task<ConverseStreamResponse> OpenStreamAsync(ModelRequest request, CancellationToken ct)
    {
        try { return await client.ConverseStreamAsync(BedrockMessageMapper.ToStreamRequest(request), ct); }
        catch (AmazonServiceException exception) { throw BedrockExceptionMapper.Map(exception); }
    }

    private static async Task<bool> MoveNextAsync(Func<Task<bool>> moveNext)
    {
        try { return await moveNext(); }
        catch (AmazonServiceException exception) { throw BedrockExceptionMapper.Map(exception); }
    }
}
