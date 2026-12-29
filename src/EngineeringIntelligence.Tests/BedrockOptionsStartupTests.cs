using Amazon.BedrockRuntime;
using EngineeringIntelligence.AI.Bedrock;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class BedrockOptionsStartupTests
{
    [Theory]
    [InlineData(256)]
    [InlineData(512)]
    [InlineData(1024)]
    public async Task Startup_AcceptsSupportedEmbeddingDimensionsWithoutCreatingClient(int dimensions)
    {
        using var host = CreateHost(dimensions);
        await host.StartAsync();
        try
        {
            var options = host.Services.GetRequiredService<IOptions<BedrockOptions>>().Value;
            Assert.Equal(dimensions, options.EmbeddingDimensions);
            Assert.Equal("amazon.titan-embed-text-v2:0", options.EmbeddingModel);
            Assert.True(options.NormalizeEmbeddings);
        }
        finally { await host.StopAsync(); }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(255)]
    [InlineData(768)]
    [InlineData(2048)]
    public async Task Startup_RejectsUnsupportedEmbeddingDimensions(int dimensions)
    {
        using var host = CreateHost(dimensions);
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains("Bedrock embedding dimensions must be 256, 512 or 1024.", exception.Failures);
    }

    private static IHost CreateHost(int dimensions) => new HostBuilder()
        .UseEnvironment("Production")
        .ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Bedrock:Region"] = "ap-southeast-2",
            ["Bedrock:ChatModel"] = "amazon.nova-micro-v1:0",
            ["Bedrock:EmbeddingDimensions"] = dimensions.ToString(System.Globalization.CultureInfo.InvariantCulture)
        }))
        .ConfigureLogging(logging => logging.ClearProviders())
        .ConfigureServices((context, services) =>
        {
            services.AddBedrockProvider(context.Configuration);
            services.AddSingleton<IAmazonBedrockRuntime>(_ =>
                throw new InvalidOperationException("Startup validation must not construct an AWS client."));
        })
        .Build();
}
