using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using static EngineeringIntelligence.IntegrationTests.ApiRegressionTests;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class RequestDiagnosticsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProblemDetails_UsesRequestTrace_AndKeepsCorrelationOnErrors(bool suppliedCorrelation)
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);
        await using var factory = new ApiFactory();
        factory.Model.Failure = new AiProviderException(AiProviderFailure.Unavailable, new Exception("private payload"));
        using var client = factory.CreateClient();
        if (suppliedCorrelation) client.DefaultRequestHeaders.Add("X-Correlation-ID", "caller-correlation");
        var response = await client.PostAsJsonAsync("/api/ai/chat", new { prompt = "hello" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var traceId = problem.GetProperty("traceId").GetString();
        Assert.Matches("^[0-9a-f]{32}$", traceId!);
        var correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        Assert.Equal(suppliedCorrelation ? "caller-correlation" : traceId, correlation);
        Assert.DoesNotContain("private payload", problem.GetRawText());
    }

    [Fact]
    public async Task StatusCodePages_UsesProblemDetailsOutsideApi_WithoutChangingApi404()
    {
        await using var factory = new ApiFactory { EnvironmentName = "Production" };
        using var client = factory.CreateClient();
        var statusPage = await client.GetAsync("/missing-page");
        Assert.Equal(HttpStatusCode.NotFound, statusPage.StatusCode);
        var problem = await statusPage.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(404, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        var api = await client.GetAsync("/api/missing-route");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.Equal("", await api.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("", 99, "Transcript is required.")]
    [InlineData(" ", 0, "Transcript is required.")]
    [InlineData(null, 0, "Transcript is required.")]
    public async Task EngineeringValidation_ReturnsFieldErrorsBeforeWorkflow(string? transcript, int mode, string expected)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/engineering/analyse", new { transcript, mode });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expected, problem.GetProperty("errors").GetProperty("transcript")[0].GetString());
        if (mode == 99) Assert.Equal("Unsupported analysis mode.", problem.GetProperty("errors").GetProperty("mode")[0].GetString());
        Assert.True(problem.TryGetProperty("traceId", out _));
        Assert.Equal(0, factory.Model.Calls);
    }

    [Theory]
    [InlineData(50_000, 200, 1)]
    [InlineData(50_001, 400, 0)]
    public async Task EngineeringValidation_EnforcesTranscriptLimit(int length, int status, int calls)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/engineering/analyse", new { transcript = new string('x', length), mode = "Single" });
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(calls, factory.Model.Calls);
        if (status == 400)
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Transcript exceeds the maximum allowed length.", problem.GetProperty("errors").GetProperty("transcript")[0].GetString());
        }
    }
}
