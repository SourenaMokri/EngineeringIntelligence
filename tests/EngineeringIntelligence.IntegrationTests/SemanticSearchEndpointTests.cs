using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class SemanticSearchEndpointTests
{
    [Fact]
    public async Task Search_ConfiguredMaxTopKCanPreservePreviousHundredResultLimit()
    {
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services => services.PostConfigure<VectorSearchOptions>(options => options.MaxTopK = 100)
        };
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/semantic-search/search", new { query = "query", topK = 100 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task IndexAndSearch_UpsertRankAndReturnExpectedContracts()
    {
        await using var factory = new ApiFactory();
        factory.Embeddings.Operation = (text, _) => Task.FromResult(new EmbeddingResult("fake",
            text.StartsWith("Other", StringComparison.Ordinal) ? [0, 1] : [1, 0], 1, 1));
        using var client = factory.CreateClient();
        var indexed = await client.PostAsJsonAsync("/api/semantic-search/documents", new { id = "db", title = "Database", content = "Connection timeout" });
        Assert.Equal(HttpStatusCode.OK, indexed.StatusCode);
        var indexJson = await indexed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("db", indexJson.GetProperty("id").GetString());
        Assert.Equal("Database", indexJson.GetProperty("title").GetString());
        Assert.True(indexJson.GetProperty("indexed").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/semantic-search/documents", new { id = "other", title = "Other", content = "Network" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/semantic-search/documents", new { id = "db", title = "Database updated", content = "Updated content" })).StatusCode);

        var search = await client.PostAsJsonAsync("/api/semantic-search/search", new { query = "timeout", topK = 1, minimumScore = 0.5 });
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        var json = await search.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("timeout", json.GetProperty("query").GetString());
        Assert.Equal(2, json.GetProperty("totalDocuments").GetInt32());
        Assert.Equal(1, json.GetProperty("resultCount").GetInt32());
        var result = Assert.Single(json.GetProperty("results").EnumerateArray());
        Assert.Equal("db", result.GetProperty("id").GetString());
        Assert.Equal("Database updated", result.GetProperty("title").GetString());
        Assert.Equal("Updated content", result.GetProperty("content").GetString());
        Assert.Equal(1d, result.GetProperty("score").GetDouble());
        Assert.Equal(4, factory.Embeddings.Calls);
    }

    [Theory]
    [InlineData("", "title", "content")]
    [InlineData("id", " ", "content")]
    [InlineData("id", "title", null)]
    public async Task Index_RejectsMissingFieldsBeforeProvider(string id, string title, string? content)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/semantic-search/documents", new { id, title, content });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Id, title and content are required.", await response.Content.ReadFromJsonAsync<string>());
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Theory]
    [InlineData(" ", 3, null, "Query is required.")]
    [InlineData("query", 0, null, "TopK must be between 1 and 50.")]
    [InlineData("query", 51, null, "TopK must be between 1 and 50.")]
    [InlineData("query", 101, null, "TopK must be between 1 and 50.")]
    [InlineData("query", 3, -1.1, "MinimumScore must be between -1 and 1.")]
    [InlineData("query", 3, 1.1, "MinimumScore must be between -1 and 1.")]
    public async Task Search_RejectsInvalidInputBeforeProvider(string query, int topK, double? minimumScore, string error)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/semantic-search/search", new { query, topK, minimumScore });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, await response.Content.ReadFromJsonAsync<string>());
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task Search_DefaultsReturnEmptyStoreResponse()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/semantic-search/search", new { query = "query" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, json.GetProperty("totalDocuments").GetInt32());
        Assert.Equal(0, json.GetProperty("resultCount").GetInt32());
        Assert.Empty(json.GetProperty("results").EnumerateArray());
    }
}
