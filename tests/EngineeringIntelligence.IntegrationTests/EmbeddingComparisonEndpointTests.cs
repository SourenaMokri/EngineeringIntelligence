using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class EmbeddingComparisonEndpointTests
{
    [Theory]
    [InlineData("/api/embeddings/compare")]
    [InlineData("/v1/embeddings/compare")]
    public async Task Compare_ReturnsSimilarityDistanceAndDimensions(string route)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(route, new { text1 = "first", text2 = "second" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, json.EnumerateObject().Count());
        Assert.Equal(1d, json.GetProperty("cosineSimilarity").GetDouble());
        Assert.Equal(0d, json.GetProperty("cosineDistance").GetDouble());
        Assert.Equal(1024, json.GetProperty("dimensions").GetInt32());
        Assert.Equal(2, factory.Embeddings.Calls);
    }

    [Theory]
    [InlineData(null, "valid")]
    [InlineData("", "valid")]
    [InlineData("valid", " ")]
    public async Task Compare_InvalidInputsDoNotInvokeProvider(string? text1, string text2)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/embeddings/compare", new { text1, text2 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Theory]
    [InlineData(5000, 200, 2)]
    [InlineData(5001, 400, 0)]
    public async Task Compare_EnforcesLengthLimit(int length, int status, int calls)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/embeddings/compare", new { text1 = "first", text2 = new string('x', length) });
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(calls, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task Generate_ApiAliasPreservesGeneration()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/embeddings", new { text = "text" })).StatusCode);
        Assert.Equal(1, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task Compare_OpenApiIncludesInputConstraintsAndResponse()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        Assert.True(document.GetProperty("paths").GetProperty("/api/embeddings/compare").TryGetProperty("post", out _));
        var schemas = document.GetProperty("components").GetProperty("schemas");
        var input = schemas.GetProperty("CompareEmbeddingsRequest").GetProperty("properties");
        Assert.Equal(5000, input.GetProperty("text1").GetProperty("maxLength").GetInt32());
        Assert.Equal(5000, input.GetProperty("text2").GetProperty("maxLength").GetInt32());
        Assert.True(schemas.GetProperty("CompareEmbeddingsResponse").GetProperty("properties").TryGetProperty("cosineSimilarity", out _));
    }
}
