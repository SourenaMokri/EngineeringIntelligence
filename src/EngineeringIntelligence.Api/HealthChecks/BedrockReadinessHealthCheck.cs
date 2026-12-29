using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EngineeringIntelligence.Api.HealthChecks;

public sealed class BedrockReadinessHealthCheck(IConfiguration configuration) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var region = configuration["Bedrock:Region"];
        var model = configuration["Bedrock:ChatModel"];

        return Task.FromResult(string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(model)
            ? HealthCheckResult.Unhealthy("Bedrock configuration is incomplete.")
            : HealthCheckResult.Healthy("Bedrock configuration is available."));
    }
}
