using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using EngineeringIntelligence.Infrastructure;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class EvaluationDatasetStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "evaluation-test-" + Guid.NewGuid().ToString("N"));
    private readonly RetrievalEvaluationOptions _options = new() { DataDirectory = "." };

    public EvaluationDatasetStoreTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);
    private FileEvaluationDatasetStore Store() => new(new EnvironmentStub(_root), Options.Create(_options));

    [Fact]
    public async Task Store_LoadsVersionedDatasetAndBaselineByAllowlistedId()
    {
        _options.Datasets["known-v1"] = "data.json";
        _options.Baselines["baseline-v1"] = "baseline.json";
        var dataset = new EvaluationDataset("known-v1", "1", [new("q", "question", [new("doc", 3)])]);
        await File.WriteAllTextAsync(Path.Combine(_root, "data.json"), JsonSerializer.Serialize(dataset));
        await File.WriteAllTextAsync(Path.Combine(_root, "baseline.json"), JsonSerializer.Serialize(new EvaluationBaseline(1, [])));
        Assert.Equal("1", (await Store().LoadDatasetAsync("known-v1", default)).Version);
        Assert.Equal(1, (await Store().LoadBaselineAsync("baseline-v1", default)).SchemaVersion);
    }

    [Fact]
    public async Task Store_RejectsArbitraryPathsAndUnsafeConfiguredNames()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Store().LoadDatasetAsync("../appsettings.json", default));
        _options.Datasets["unsafe"] = "../outside.json";
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store().LoadDatasetAsync("unsafe", default));
    }

    [Fact]
    public async Task Store_RejectsMissingOversizedOrMalformedFiles()
    {
        _options.Datasets["missing"] = "missing.json";
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store().LoadDatasetAsync("missing", default));
        _options.Datasets["large"] = "large.json";
        _options.MaxDatasetBytes = 8;
        await File.WriteAllTextAsync(Path.Combine(_root, "large.json"), new string('x', 9));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store().LoadDatasetAsync("large", default));
        _options.Datasets["bad"] = "bad.json";
        await File.WriteAllTextAsync(Path.Combine(_root, "bad.json"), "{");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Store().LoadDatasetAsync("bad", default));
    }

    [Fact]
    public void VersionedSample_HasCanonicalLabelsFromInspectedPostgresCorpus()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "EngineeringIntelligence.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        using var seed = JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName,
            "tests/EngineeringIntelligence.IntegrationTests/Fixtures/retrieval-postgres-documents.json")));
        var ids = seed.RootElement.EnumerateArray().Select(document => document.GetProperty("id").GetString()).ToHashSet();
        var dataset = JsonSerializer.Deserialize<EvaluationDataset>(File.ReadAllText(Path.Combine(root.FullName,
            "src/EngineeringIntelligence.Api/EvaluationData/local-documents-v1.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(dataset.Queries.Count >= 10);
        EvaluationValidation.ValidateQueries(dataset.Queries, 3, dataset.Filters, new());
        Assert.All(dataset.Queries.SelectMany(query => query.RelevantDocuments), document => Assert.Contains(document.DocumentId, ids));
        Assert.Null(dataset.Filters);
        Assert.Equal(6, ids.Count);
        var rootQueries = JsonSerializer.Deserialize<EvaluationQuery[]>(File.ReadAllText(Path.Combine(root.FullName,
            "retrieval-dataset.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(EvaluationValidation.Fingerprint(dataset.Queries, null), EvaluationValidation.Fingerprint(rootQueries, null));
    }

    [Fact]
    public void Options_RejectInvalidLimitsAndQualityThresholds()
    {
        Assert.True(_options.IsValid());
        _options.MaxTopK = 21;
        Assert.False(_options.IsValid());
        Assert.False(new RetrievalQualityGates { MinimumRecall = double.NaN }.IsValid());
        Assert.False(new RetrievalQualityGates { MaximumNdcgRegression = -0.1 }.IsValid());
    }

    private sealed class EnvironmentStub(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
