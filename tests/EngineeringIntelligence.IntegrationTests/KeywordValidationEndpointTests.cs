using System.Net;
using System.Net.Http.Json;
using System.Text;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class KeywordValidationEndpointTests
{
    [Theory]
    [InlineData(null, 5)]
    [InlineData("", 5)]
    [InlineData(" ", 5)]
    [InlineData("payment", 0)]
    [InlineData("payment", 101)]
    public async Task InvalidQueryOrLimit_ReturnsProblemDetailsWithoutProviderCalls(string? query, int topK)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/search/keyword", new { query, topK });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Invalid keyword search request", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, factory.Embeddings.Calls);
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData("""{"query":"payment","filters":{"unknown":"value"}}""")]
    [InlineData("""{"query":"payment","filters":{"service":" "}}""")]
    [InlineData("""{"query":"payment","filters":{"tenantId":"tenant-b"}}""")]
    [InlineData("""{"query":"payment","tenantId":"tenant-b"}""")]
    public async Task InvalidFiltersOrAccessOverride_Return400(string json)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsync("/api/search/keyword", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task OversizedQuery_Returns400()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/search/keyword", new { query = new string('x', 2001) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
