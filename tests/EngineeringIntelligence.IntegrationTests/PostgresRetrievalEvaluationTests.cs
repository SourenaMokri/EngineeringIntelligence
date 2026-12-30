using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;

namespace EngineeringIntelligence.IntegrationTests;

public sealed partial class PostgresVectorSearchTests
{
    [PostgresFact]
    public async Task ActualCorpus_AllFourStrategiesRetrieveCanonicalIdsAndScoreKnownQueries()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "EngineeringIntelligence.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        using var snapshot = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root.FullName,
            "tests/EngineeringIntelligence.IntegrationTests/Fixtures/retrieval-postgres-documents.json")));
        var documents = snapshot.RootElement.EnumerateArray().ToArray();
        var dataset = JsonSerializer.Deserialize<EvaluationDataset>(await File.ReadAllTextAsync(Path.Combine(root.FullName,
            "src/EngineeringIntelligence.Api/EvaluationData/local-documents-v1.json")), jsonOptions)!;
        var vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);
        for (var index = 0; index < documents.Length; index++)
        {
            var row = documents[index];
            var id = row.GetProperty("id").GetString()!;
            var vector = new float[1024];
            vector[index] = 1;
            vectors.Add(id, vector);
            // Exact content/identity/metadata copied read-only from the real six-document corpus.
            // Only vectors are deterministic test doubles, in this test's disposable schema.
            await Store().UpsertAsync(new VectorDocument(id, row.GetProperty("title").GetString()!,
                row.GetProperty("content").GetString()!, vector, row.GetProperty("tenant_id").GetString()!,
                JsonSerializer.Deserialize<DocumentMetadata>(row.GetProperty("metadata").GetRawText(), jsonOptions)), default);
        }

        await using var factory = KeywordApi();
        factory.Embeddings.Operation = (query, token) =>
        {
            token.ThrowIfCancellationRequested();
            var expected = dataset.Queries.Single(item => item.Query == query).RelevantDocuments.First().DocumentId;
            return Task.FromResult(new EmbeddingResult("deterministic-test-embedding", vectors[expected], 1, 0));
        };
        factory.Model.Output = JsonSerializer.Serialize(new
        {
            results = Enumerable.Range(1, documents.Length).Select(id => new { id, score = 1d / id })
        });
        using var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/evaluation/retrieval/benchmark-dataset",
            new DatasetBenchmarkRequest("local-documents-v1", ["semantic", "keyword", "hybrid", "reranked"], 3));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reports = (await response.Content.ReadFromJsonAsync<EvaluationReport[]>())!;
        Assert.Equal(4, reports.Length);
        foreach (var report in reports)
        {
            Assert.True(report.Summary.PrecisionAtK > 0);
            Assert.True(report.Summary.RecallAtK > 0);
            Assert.True(report.Summary.HitRateAtK > 0);
            Assert.True(report.Summary.MrrAtK > 0);
            Assert.True(report.Summary.NdcgAtK > 0);
            Assert.All(report.Results, result =>
            {
                Assert.True(result.RelevantResultCount > 0, $"{report.Strategy}: {result.Query}");
                Assert.All(result.RetrievedDocumentIds, id => Assert.Contains(id, vectors.Keys));
                Assert.All(result.MatchedDocumentIds, id => Assert.Contains(id, result.ExpectedDocumentIds));
                Assert.Equal(result.RelevantResultCount, result.RetrievedRelevanceGrades.Count(item => item.Relevance > 0));
            });
        }
        Assert.True(factory.Model.Calls > 0); // Existing Bedrock adapter, with an in-process fake provider.
    }
}
