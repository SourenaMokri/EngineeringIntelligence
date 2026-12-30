using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class ReindexJobProcessor(IEmbeddingIndexStore store, IEmbeddingVersionResolver resolver,
    EmbeddingChunker chunker, VersionedIndexingService indexer, IOptions<EmbeddingVersioningOptions> options,
    ILogger<ReindexJobProcessor> logger)
{
    public async Task ProcessAsync(ReindexLease initial, CancellationToken token)
    {
        var version = (await store.ListAsync(token)).Single(v => v.Id == initial.VersionId);
        var profile = await resolver.GetByVersionAsync(version.Version, token);
        await store.EnsureIndexAsync(profile, token);
        var job = initial;
        using var activity = AiTelemetry.ActivitySource.StartActivity("embedding.reindex");
        activity?.SetTag("embedding.version", profile.Version);
        activity?.SetTag("reindex.job_id", job.Id);
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var documents = await store.BatchAsync(job, options.Value.BatchSize, token);
            if (documents.Count == 0)
            {
                if (await store.FinishPassAsync(job, options.Value.MaxReconciliationPasses, token)) break;
                job = job with { CursorId = "", Passes = job.Passes + 1 };
                continue;
            }
            await Parallel.ForEachAsync(documents, new ParallelOptions
            { MaxDegreeOfParallelism = options.Value.Concurrency, CancellationToken = token }, async (document, ct) =>
            {
                var currentChunk = document.Id;
                try
                {
                    var previous = await store.ExistingAsync(job.VersionId, document.Id, ct);
                    var prepared = new List<PreparedEmbedding>();
                    var skipped = 0;
                    foreach (var chunk in chunker.Split(document, profile))
                    {
                        currentChunk = chunk.Id;
                        previous.TryGetValue(chunk.Id, out var existing);
                        var value = await indexer.PrepareAsync(chunk, profile, existing, ct);
                        if (ReferenceEquals(value, existing)) skipped++;
                        prepared.Add(value);
                    }
                    if (await store.CommitAsync(job, document, prepared, skipped, ct))
                    {
                        EmbeddingVersionTelemetry.Chunks.Add(prepared.Count - skipped, new KeyValuePair<string, object?>("outcome", "indexed"));
                        EmbeddingVersionTelemetry.Chunks.Add(skipped, new KeyValuePair<string, object?>("outcome", "skipped"));
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    await store.FailDocumentAsync(job, document, currentChunk, ex.GetType().Name, ct);
                    EmbeddingVersionTelemetry.Chunks.Add(1, new KeyValuePair<string, object?>("outcome", "failed"));
                    logger.LogWarning("Re-index chunk failed. JobId: {JobId}, ErrorType: {ErrorType}", job.Id, ex.GetType().Name);
                }
            });
            job = job with { CursorId = documents[^1].Id };
            await store.AdvanceCursorAsync(job, job.CursorId, token);
        }
        EmbeddingVersionTelemetry.JobDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds);
        logger.LogInformation("Re-index pass finished. JobId: {JobId}, VersionId: {VersionId}", job.Id, job.VersionId);
    }
}
