using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EngineeringIntelligence.Tests;

public sealed class VectorSearchOptionsTests
{
    [Theory]
    [InlineData("relaxed_order")]
    [InlineData("invalid")]
    public async Task UnsupportedIterativeMode_RejectsStartup(string mode)
    {
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?> { ["VectorSearch:HnswIterativeScan"] = mode }))
            .ConfigureServices((context, services) => { services.AddInfrastructure(context.Configuration); services.RemoveAll<IHostedService>(); })
            .Build();
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(1001, 50)]
    [InlineData(40, 0)]
    [InlineData(40, 1001)]
    public async Task InvalidOptions_RejectApplicationStartup(int efSearch, int maxTopK)
    {
        using var host = CreateHost(efSearch, maxTopK);
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(40, 50)]
    [InlineData(1000, 1000)]
    public async Task SupportedOptions_BindAndStart(int efSearch, int maxTopK)
    {
        using var host = CreateHost(efSearch, maxTopK);
        await host.StartAsync();
        var options = host.Services.GetRequiredService<IOptions<VectorSearchOptions>>().Value;
        Assert.Equal(efSearch, options.HnswEfSearch);
        Assert.Equal(maxTopK, options.MaxTopK);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(40, 3, 40)]
    [InlineData(40, 50, 50)]
    [InlineData(100, 10, 100)]
    public void EffectiveEfSearch_IsMaximumOfConfigurationAndRequestedTopK(int configured, int topK, int expected)
        => Assert.Equal(expected, new VectorSearchOptions { HnswEfSearch = configured }.GetEffectiveEfSearch(topK));

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(51)]
    public async Task InvalidTopK_IsRejectedBeforeOpeningDatabase(int topK)
    {
        await using var source = NpgsqlDataSource.Create("Host=localhost;Port=1;Database=unused;Username=unused");
        var store = new PostgresVectorStore(source, new TestTenantContext(), Options.Create(new VectorSearchOptions()), NullLogger<PostgresVectorStore>.Instance);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SearchAsync([1], topK, null, CancellationToken.None));
    }

    private static IHost CreateHost(int efSearch, int maxTopK) => new HostBuilder()
        .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["VectorSearch:HnswEfSearch"] = efSearch.ToString(),
            ["VectorSearch:MaxTopK"] = maxTopK.ToString()
        }))
        .ConfigureServices((context, services) =>
        {
            services.AddInfrastructure(context.Configuration);
            services.RemoveAll<IHostedService>();
        }).Build();
}
