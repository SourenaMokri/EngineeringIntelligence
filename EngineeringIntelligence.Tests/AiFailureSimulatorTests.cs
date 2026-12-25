using System.Net;
using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;

namespace EngineeringIntelligence.Tests;

public sealed class AiFailureSimulatorTests
{
    [Theory]
    [InlineData("success", 1, 0)]
    [InlineData("retry", 3, 0)]
    [InlineData("fallback", 3, 1)]
    public async Task RunAsync_ReturnsAttemptCounts(
        string scenario, int primaryAttempts, int fallbackAttempts)
    {
        var result = await CreateSimulator().RunAsync(scenario, CancellationToken.None);

        Assert.Equal(scenario, result.Scenario);
        Assert.Equal(primaryAttempts, result.PrimaryAttempts);
        Assert.Equal(fallbackAttempts, result.FallbackAttempts);
        Assert.True(result.ElapsedMilliseconds >= 0);
    }

    [Theory]
    [InlineData("validation", HttpStatusCode.BadRequest)]
    [InlineData("unknown", HttpStatusCode.BadRequest)]
    [InlineData("throttle", HttpStatusCode.TooManyRequests)]
    public async Task RunAsync_Failure_PropagatesStatusCode(
        string scenario, HttpStatusCode expectedStatus)
    {
        var exception = await Assert.ThrowsAsync<SimulatedAiException>(() =>
            CreateSimulator().RunAsync(scenario, CancellationToken.None));

        Assert.Equal(expectedStatus, exception.StatusCode);
    }

    [Fact]
    public async Task RunAsync_CircuitState_PersistsAcrossRequests()
    {
        var simulator = CreateSimulator();

        for (var i = 0; i < 4; i++)
        {
            await Assert.ThrowsAsync<SimulatedAiException>(() =>
                simulator.RunAsync("circuit", CancellationToken.None));
        }

        await Assert.ThrowsAsync<BrokenCircuitException>(() =>
            simulator.RunAsync("recover", CancellationToken.None));

        var result = await simulator.RunAsync("success", CancellationToken.None);
        Assert.Equal(1, result.PrimaryAttempts);
    }

    private static AiFailureSimulator CreateSimulator() => new(
        Options.Create(new AiResilienceOptions { BaseDelayMilliseconds = 1 }),
        NullLogger<AiResiliencePipeline>.Instance,
        NullLogger<AiFailureSimulator>.Instance);
}
