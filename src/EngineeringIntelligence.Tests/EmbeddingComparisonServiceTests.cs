using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Logging.Abstractions;

namespace EngineeringIntelligence.Tests;

public sealed class EmbeddingComparisonServiceTests
{
    [Fact]
    public async Task CompareAsync_StartsBothEmbeddingsAndPropagatesCancellationToken()
    {
        var first = new TaskCompletionSource<EmbeddingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<EmbeddingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        var calls = new List<string>();
        var provider = new FakeEmbeddingService((text, token) =>
        {
            Assert.Equal(cancellation.Token, token);
            calls.Add(text);
            return text == "first" ? first.Task : second.Task;
        });
        var service = CreateService(provider);

        var comparison = service.CompareAsync("first", "second", cancellation.Token);
        Assert.Equal(new[] { "first", "second" }, calls);
        Assert.False(comparison.IsCompleted);
        first.SetResult(Result([1, 0]));
        second.SetResult(Result([0, 1]));

        var response = await comparison;
        Assert.Equal(0, response.CosineSimilarity);
        Assert.Equal(1, response.CosineDistance);
        Assert.Equal(2, response.Dimensions);
    }

    [Theory]
    [InlineData("", "valid")]
    [InlineData("valid", " ")]
    [InlineData(null, "valid")]
    public async Task CompareAsync_ValidatesBothInputsBeforeAnyProviderCall(string? first, string second)
    {
        var provider = new FakeEmbeddingService((_, _) => throw new InvalidOperationException("Must not invoke provider"));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => CreateService(provider).CompareAsync(first!, second, CancellationToken.None));
    }

    [Fact]
    public async Task CompareAsync_RejectsOversizedSecondInputBeforeAnyProviderCall()
    {
        var provider = new FakeEmbeddingService((_, _) => throw new InvalidOperationException("Must not invoke provider"));
        await Assert.ThrowsAsync<ArgumentException>(() => CreateService(provider).CompareAsync("valid", new string('x', 5001), CancellationToken.None));
    }

    [Fact]
    public async Task CompareAsync_PropagatesProviderFailureWithoutRetryingComparison()
    {
        var failure = new AiProviderException(AiProviderFailure.Unavailable, new InvalidOperationException("Provider unavailable"));
        var calls = 0;
        var provider = new FakeEmbeddingService((_, _) =>
        {
            calls++;
            return Task.FromException<EmbeddingResult>(failure);
        });
        var thrown = await Assert.ThrowsAsync<AiProviderException>(() => CreateService(provider).CompareAsync("first", "second", CancellationToken.None));
        Assert.Same(failure, thrown);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task CompareAsync_RejectsPreCancellationBeforeProviderCalls()
    {
        var provider = new FakeEmbeddingService((_, _) => throw new InvalidOperationException("Must not invoke provider"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateService(provider).CompareAsync("first", "second", cancellation.Token));
    }

    [Fact]
    public async Task CompareAsync_PropagatesInFlightCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var provider = new FakeEmbeddingService(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Result([1]);
        });
        var comparison = CreateService(provider).CompareAsync("first", "second", cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => comparison);
    }

    private static EmbeddingResult Result(float[] vector) => new("fake", vector, 1, 1);
    private static EmbeddingComparisonService CreateService(IEmbeddingService service) => new(service, NullLogger<EmbeddingComparisonService>.Instance);
    private sealed class FakeEmbeddingService(Func<string, CancellationToken, Task<EmbeddingResult>> generate) : IEmbeddingService
    {
        public Task<EmbeddingResult> EmbedAsync(string text, CancellationToken cancellationToken = default) => generate(text, cancellationToken);
    }
}
