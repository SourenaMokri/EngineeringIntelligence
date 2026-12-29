using System.Net;
using System.Net.Http.Json;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class HybridSearchEndpointTests
{
    [Theory]
    [InlineData(null, 5)]
    [InlineData(" ", 5)]
    [InlineData("query", 0)]
    [InlineData("query", 21)]
    public async Task InvalidRequest_Returns400WithoutEmbedding(string? query, int topK)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/search/hybrid", new { query, topK });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task OversizedQuery_Returns400()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/search/hybrid", new { query = new string('x', 2001) })).StatusCode);
        Assert.Equal(0, factory.Embeddings.Calls);
    }
}
