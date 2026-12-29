using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class KeywordSearchOptionsTests
{
    [Theory]
    [InlineData(0, 100, 2000)]
    [InlineData(101, 100, 2000)]
    [InlineData(5, 101, 2000)]
    [InlineData(5, 100, 0)]
    public async Task InvalidSettings_RejectStartup(int defaultTopK, int maxTopK, int length)
    {
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["KeywordSearch:DefaultTopK"] = defaultTopK.ToString(),
                ["KeywordSearch:MaxTopK"] = maxTopK.ToString(),
                ["KeywordSearch:MaxQueryLength"] = length.ToString()
            }))
            .ConfigureServices((context, services) => { services.AddInfrastructure(context.Configuration); services.RemoveAll<IHostedService>(); })
            .Build();
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }
}
