using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class MetadataSearchEndpointTests
{
    [Fact]
    public async Task MetadataAndFilters_PreserveOldRequestsAndReturnMetadata()
    {
        await using var factory = new ApiFactory();
        var embeddedTexts = new List<string>();
        factory.Embeddings.Operation = (text, _) =>
        {
            embeddedTexts.Add(text);
            return Task.FromResult(new EmbeddingResult("fake", [1, 0], 1, 1));
        };
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/semantic-search/documents", new
        {
            id = "prod", title = "Runbook", content = "Connection timeout",
            metadata = new { department = "Engineering", environment = "prod", tags = new[] { "aws", "sql" } }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/semantic-search/documents", new { id = "old", title = "Old", content = "content" })).StatusCode);
        var search = await client.PostAsJsonAsync("/api/semantic-search/search", new
        {
            query = "timeout", filters = new { department = "Engineering", environment = "prod", tags = new[] { "sql", "aws" } }
        });
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        var json = await search.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetProperty("totalDocuments").GetInt32());
        Assert.Equal(1, json.GetProperty("resultCount").GetInt32());
        var result = Assert.Single(json.GetProperty("results").EnumerateArray());
        Assert.Equal("Engineering", result.GetProperty("metadata").GetProperty("department").GetString());
        Assert.False(result.GetProperty("metadata").TryGetProperty("severity", out _));
        Assert.False(result.TryGetProperty("tenantId", out _));
        Assert.Equal(3, factory.Embeddings.Calls); // Two indexing calls, one query; none for filters.
        Assert.Equal(new[] { "Runbook\nConnection timeout", "Old\ncontent", "timeout" }, embeddedTexts);
        var unfiltered = await client.PostAsJsonAsync("/api/semantic-search/search", new { query = "timeout" });
        Assert.Equal(2, (await unfiltered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("resultCount").GetInt32());
    }

    [Theory]
    [InlineData("""{"query":"query","filters":{"unknown":"value"}}""")]
    [InlineData("""{"query":"query","filters":{"department":" "}}""")]
    [InlineData("""{"query":"query","filters":{"tags":[""]}}""")]
    [InlineData("""{"query":"query","filters":{"tags":"aws"}}""")]
    [InlineData("""{"query":"query","tenantId":"tenant-b"}""")]
    [InlineData("""{"query":"query","filters":{"tenantId":"tenant-b"}}""")]
    public async Task InvalidFiltersOrBodyTenant_Return400BeforeEmbedding(string json)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsync("/api/semantic-search/search", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task BodyTenant_IsRejectedForIndexing()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/semantic-search/documents", new { id = "id", title = "title", content = "content", tenantId = "tenant-b" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task TrustedTenantContext_IsolatesApiReadsAndRejectsOverwrite()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/semantic-search/documents", new { id = "id", title = "original", content = "content" })).StatusCode);
        factory.Tenant.TenantId = "tenant-b";
        var search = await client.PostAsJsonAsync("/api/semantic-search/search", new { query = "query" });
        var json = await search.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, json.GetProperty("totalDocuments").GetInt32());
        Assert.Equal(0, json.GetProperty("resultCount").GetInt32());
        var conflict = await client.PostAsJsonAsync("/api/semantic-search/documents", new { id = "id", title = "replacement", content = "content" });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        factory.Tenant.TenantId = "tenant-a";
        var original = await client.PostAsJsonAsync("/api/semantic-search/search", new { query = "query" });
        Assert.Equal("original", (await original.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("title").GetString());
    }
}
