using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class HealthEndpointTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Probes_ReportHealthyWithoutCallingModel_AndPreserveLegacyHealth(string environment)
    {
        await using var factory = new ApiFactory { EnvironmentName = environment };
        using var client = factory.CreateClient();
        foreach (var path in new[] { "/health/live", "/health/ready" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
            Assert.Equal("text/plain", response.Content.Headers.ContentType!.MediaType);
            Assert.True(response.Headers.Contains("X-Correlation-ID"));
        }
        var legacy = await client.GetFromJsonAsync<JsonElement>("/health");
        Assert.Equal("Healthy", legacy.GetProperty("status").GetString());
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData("Bedrock:Region")]
    [InlineData("Bedrock:ChatModel")]
    public async Task Readiness_RejectsIncompleteConfiguration_WhileLivenessRemainsHealthy(string key)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        // Startup already succeeded; simulate a later configuration change in memory.
        factory.Services.GetRequiredService<IConfiguration>()[key] = " ";
        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync());
        var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("Healthy", await live.Content.ReadAsStringAsync());
        Assert.Equal(0, factory.Model.Calls);
    }
}
