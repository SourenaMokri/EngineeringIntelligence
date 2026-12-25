using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Contracts;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Net;

namespace EngineeringIntelligence.Api.Services;

public sealed class AiFailureSimulator
{
    private readonly AiResiliencePipeline _circuitPipeline;

    private readonly IOptions<AiResilienceOptions> _options;

    private readonly ILogger<AiResiliencePipeline> _pipelineLogger;

    private readonly ILogger<AiFailureSimulator> _logger;

    public AiFailureSimulator(
        IOptions<AiResilienceOptions> options,
        ILogger<AiResiliencePipeline> pipelineLogger,
        ILogger<AiFailureSimulator> logger)
    {
        _options = options;
        _pipelineLogger = pipelineLogger;
        _logger = logger;

        _circuitPipeline = new AiResiliencePipeline(
            options,
            pipelineLogger);
    }

    public async Task<AiSimulationResult> RunAsync(
        string scenario,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        var primaryAttempts = 0;
        var fallbackAttempts = 0;

        var pipeline = scenario is "circuit" or "recover"
            ? _circuitPipeline
            : new AiResiliencePipeline(
                _options,
                _pipelineLogger);

        async Task<string> Primary(CancellationToken ct)
        {
            primaryAttempts++;

            _logger.LogInformation(
                "Scenario {Scenario}, primary attempt {Attempt}",
                scenario,
                primaryAttempts);

            switch (scenario)
            {
                case "success":
                case "recover":
                    return "Primary model succeeded.";

                case "retry":
                    if (primaryAttempts <= 2)
                    {
                        throw new SimulatedAiException(
                            HttpStatusCode.TooManyRequests,
                            "Simulated throttling.");
                    }

                    return "Recovered after two retries.";

                case "throttle":
                    throw new SimulatedAiException(
                        HttpStatusCode.TooManyRequests,
                        "Model is throttled.");

                case "validation":
                    throw new SimulatedAiException(
                        HttpStatusCode.BadRequest,
                        "Invalid request.");

                case "timeout":
                    await Task.Delay(
                        TimeSpan.FromSeconds(60),
                        ct);

                    return "Delayed response.";

                case "circuit":
                case "fallback":
                    throw new SimulatedAiException(
                        HttpStatusCode.ServiceUnavailable,
                        "Model unavailable.");

                default:
                    throw new SimulatedAiException(
                        HttpStatusCode.BadRequest,
                        "Unknown simulation scenario.");
            }
        }

        Task<string> Fallback(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            fallbackAttempts++;

            AiTelemetry.RecordFallback("simulated-primary", "simulated-fallback", simulated: true);

            _logger.LogInformation(
                "Executing simulated fallback model.");

            return Task.FromResult(
                "Fallback model succeeded.");
        }

        Func<CancellationToken, Task<string>>?
            fallback = scenario == "fallback"
                ? Fallback
                : null;

        var result = await pipeline.ExecuteAsync(
            Primary,
            cancellationToken,
            fallback,
            modelId: "simulated-primary",
            simulated: true);

        stopwatch.Stop();

        return new AiSimulationResult(
            scenario,
            result,
            primaryAttempts,
            fallbackAttempts,
            stopwatch.ElapsedMilliseconds);
    }
}
