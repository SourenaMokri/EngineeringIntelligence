using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class EmbeddingEndpointTests
{
    [Fact]
    public async Task Generate_ReturnsActualVectorAndMetadata()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/v1/embeddings", new { text = "Database connection timeout" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(5, json.EnumerateObject().Count());
        Assert.Equal("amazon.titan-embed-text-v2:0", json.GetProperty("modelId").GetString());
        Assert.Equal(1024, json.GetProperty("dimensions").GetInt32());
        Assert.Equal(1024, json.GetProperty("embedding").GetArrayLength());
        Assert.Equal(1f, json.GetProperty("embedding")[0].GetSingle());
        Assert.Equal(3, json.GetProperty("inputTokens").GetInt32());
        Assert.Equal(150, json.GetProperty("durationMs").GetInt64());
        Assert.True(response.Headers.Contains("X-Correlation-ID"));
        Assert.Equal(1, factory.Embeddings.Calls);
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Generate_RejectsMissingOrBlankInputBeforeProvider(string? text)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/v1/embeddings", new { text });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Embeddings.Calls);
    }

    [Theory]
    [InlineData(50_000, 200, 1)]
    [InlineData(50_001, 400, 0)]
    public async Task Generate_EnforcesInputLength(int length, int status, int calls)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/v1/embeddings", new { text = new string('x', length) });
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(calls, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task Generate_MapsInvalidProviderOutputToExistingProblemDetails()
    {
        await using var factory = new ApiFactory();
        factory.Embeddings.Operation = (_, _) => throw new AiProviderException(AiProviderFailure.InvalidResponse,
            new InvalidDataException("private embedding values"));
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/v1/embeddings", new { text = "text" });
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Invalid AI provider response", problem.GetProperty("title").GetString());
        Assert.True(problem.TryGetProperty("traceId", out _));
        Assert.DoesNotContain("private embedding values", problem.GetRawText());
    }

    [Fact]
    public async Task Generate_ReusesHttpRateLimitWithoutAnotherProviderCall()
    {
        await using var factory = new ApiFactory { RequestsPerMinute = 1 };
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/v1/embeddings", new { text = "one" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/v1/embeddings", new { text = "two" })).StatusCode);
        Assert.Equal(1, factory.Embeddings.Calls);
    }

    [Fact]
    public async Task Generate_IsDocumentedWithVectorResponseSchema()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var endpoint = document.GetProperty("paths").GetProperty("/v1/embeddings").GetProperty("post");
        Assert.True(endpoint.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        Assert.True(endpoint.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(endpoint.GetProperty("responses").TryGetProperty("400", out _));
        var response = document.GetProperty("components").GetProperty("schemas").GetProperty("EmbeddingResponse");
        Assert.True(response.GetProperty("properties").GetProperty("embedding").TryGetProperty("items", out _));
        var request = document.GetProperty("components").GetProperty("schemas").GetProperty("EmbeddingRequest");
        Assert.Equal(50_000, request.GetProperty("properties").GetProperty("text").GetProperty("maxLength").GetInt32());
        Assert.Equal(0, factory.Embeddings.Calls);
    }
}
