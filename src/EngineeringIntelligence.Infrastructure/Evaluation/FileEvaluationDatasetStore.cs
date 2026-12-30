using System.Text.Json;
using EngineeringIntelligence.AI.Core;
using EngineeringIntelligence.Application;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Infrastructure;

public sealed class FileEvaluationDatasetStore(IHostEnvironment environment,
    IOptions<RetrievalEvaluationOptions> options) : IEvaluationDatasetStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<EvaluationDataset> LoadDatasetAsync(string id, CancellationToken cancellationToken)
        => LoadAsync<EvaluationDataset>(id, options.Value.Datasets, cancellationToken);

    public Task<EvaluationBaseline> LoadBaselineAsync(string id, CancellationToken cancellationToken)
        => LoadAsync<EvaluationBaseline>(id, options.Value.Baselines, cancellationToken);

    private async Task<T> LoadAsync<T>(string id, Dictionary<string, string> allowlist, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id) || !allowlist.TryGetValue(id, out var filename))
            throw new ArgumentException("Unknown evaluation dataset or baseline identifier.");
        // Only a configured leaf filename may be read under the administrator-configured root.
        if (string.IsNullOrWhiteSpace(filename) || filename.IndexOfAny(['/', '\\', ':']) >= 0
            || Path.GetFileName(filename) != filename || !filename.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Evaluation files must be JSON filenames within the configured directory.");
        var directory = Path.GetFullPath(options.Value.DataDirectory, environment.ContentRootPath);
        var path = Path.Combine(directory, filename);
        var info = new FileInfo(path);
        if (!info.Exists) throw new InvalidOperationException("The configured evaluation file is unavailable.");
        if (info.Length > options.Value.MaxDatasetBytes || info.LinkTarget is not null)
            throw new InvalidOperationException("Evaluation file exceeds its size limit or is a symbolic link.");
        await using var stream = File.OpenRead(path);
        if (stream.Length > options.Value.MaxDatasetBytes)
            throw new InvalidOperationException("Evaluation file exceeds its size limit.");
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken)
                ?? throw new InvalidOperationException("The configured evaluation file is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("The configured evaluation file contains invalid JSON.", exception);
        }
    }
}
