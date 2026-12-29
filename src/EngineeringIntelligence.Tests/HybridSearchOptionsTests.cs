using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class HybridSearchOptionsTests
{
    [Theory]
    [InlineData("RrfK", "0")]
    [InlineData("CandidateMultiplier", "0")]
    [InlineData("CandidateMultiplier", "101")]
    [InlineData("MaxCandidates", "19")]
    [InlineData("MaxCandidates", "101")]
    [InlineData("MaxCandidates", "1001")]
    [InlineData("BranchTimeoutSeconds", "0")]
    [InlineData("BranchTimeoutSeconds", "121")]
    [InlineData("SemanticWeight", "NaN")]
    [InlineData("KeywordWeight", "Infinity")]
    [InlineData("SemanticWeight", "0")]
    public async Task InvalidOptions_RejectStartup(string key, string value)
    {
        using var host = Host(key, value);
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public async Task Defaults_BindAndStart()
    {
        using var host = Host("RrfK", "60");
        await host.StartAsync();
        var options = host.Services.GetRequiredService<IOptions<HybridSearchOptions>>().Value;
        Assert.Equal(4, options.CandidateMultiplier);
        Assert.Equal(100, options.MaxCandidates);
        Assert.True(options.EnablePartialResults);
        await host.StopAsync();
    }

    private static IHost Host(string key, string value) => new HostBuilder()
        .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?> { ["HybridSearch:" + key] = value }))
        .ConfigureServices((context, services) => { services.AddInfrastructure(context.Configuration); services.RemoveAll<IHostedService>(); })
        .Build();
}
