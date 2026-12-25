using EngineeringIntelligence.Api.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EngineeringIntelligence.Tests;

public sealed class BedrockReadinessHealthCheckTests
{
    [Theory]
    [InlineData("ap-southeast-2", "amazon.nova-micro-v1:0", HealthStatus.Healthy)]
    [InlineData(null, "amazon.nova-micro-v1:0", HealthStatus.Unhealthy)]
    [InlineData(" ", "amazon.nova-micro-v1:0", HealthStatus.Unhealthy)]
    [InlineData("ap-southeast-2", null, HealthStatus.Unhealthy)]
    [InlineData("ap-southeast-2", " ", HealthStatus.Unhealthy)]
    public async Task CheckHealth_ReportsConfigurationPresence(string? region, string? model, HealthStatus status)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bedrock:Region"] = region,
            ["Bedrock:ChatModel"] = model
        }).Build();
        var result = await new BedrockReadinessHealthCheck(configuration).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(status, result.Status);
        Assert.Equal(status == HealthStatus.Healthy ? "Bedrock configuration is available." : "Bedrock configuration is incomplete.", result.Description);
    }
}
