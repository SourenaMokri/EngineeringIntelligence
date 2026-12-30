using System.Net.Http.Json;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.IntegrationTests;

public sealed class LiveBedrockFactAttribute : FactAttribute
{
    public LiveBedrockFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RUN_LIVE_RETRIEVAL_TESTS") != "1")
            Skip = "Set RUN_LIVE_RETRIEVAL_TESTS=1 and start a seeded Development API to opt in to AWS costs.";
    }
}

public sealed class LiveRetrievalEvaluationTests
{
    [LiveBedrockFact]
    [Trait("Category", "LiveBedrock")]
    public async Task SeededDataset_CanBeEvaluatedUsingTheRunningBedrockPipeline()
    {
        // The running API owns credentials, clients, retries, telemetry and tenant resolution.
        using var client = new HttpClient { BaseAddress = new Uri("http://localhost:5000"), Timeout = TimeSpan.FromMinutes(3) };
        var response = await client.PostAsJsonAsync("/api/evaluation/retrieval/benchmark-dataset",
            new DatasetBenchmarkRequest("local-documents-v1", ["semantic", "keyword", "hybrid", "reranked"], 3));
        response.EnsureSuccessStatusCode();
        var reports = await response.Content.ReadFromJsonAsync<EvaluationReport[]>();
        Assert.Equal(4, reports!.Length);
        Assert.All(reports, report => Assert.True(report.TotalQueries >= 10));
        Assert.All(reports, report => Assert.True(report.Summary.NdcgAtK > 0));
    }
}
