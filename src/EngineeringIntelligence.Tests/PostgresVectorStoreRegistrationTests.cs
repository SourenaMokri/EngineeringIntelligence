using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Npgsql;

namespace EngineeringIntelligence.Tests;

public sealed class PostgresVectorStoreRegistrationTests
{
    [Fact]
    public async Task Registration_UsesScopedPostgresStoreAndSharedDataSourceWithoutConnecting()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:VectorDatabase"] = "Host=localhost;Port=5433;Database=ai_engineering;Username=ai_user;Pooling=true;Maximum Pool Size=50"
        }).Build();
        var services = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(configuration).AddInfrastructure(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        await using var provider = services.BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        var store = first.ServiceProvider.GetRequiredService<IVectorStore>();
        Assert.IsType<PostgresVectorStore>(store);
        Assert.Same(store, first.ServiceProvider.GetRequiredService<IVectorStore>());
        Assert.NotSame(store, second.ServiceProvider.GetRequiredService<IVectorStore>());
        Assert.Same(first.ServiceProvider.GetRequiredService<NpgsqlDataSource>(), second.ServiceProvider.GetRequiredService<NpgsqlDataSource>());
    }

    [Fact]
    public async Task Registration_RejectsMissingConnectionString()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection().AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();

        var error = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<NpgsqlDataSource>());
        Assert.Equal("VectorDatabase connection string is missing.", error.Message);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
