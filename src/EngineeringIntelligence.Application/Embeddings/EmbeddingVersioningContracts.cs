using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public sealed class EmbeddingVersioningOptions
{
    public const string SectionName = "EmbeddingVersioning";
    public bool Enabled { get; set; }
    public int BatchSize { get; set; } = 25;
    public int Concurrency { get; set; } = 2;
    public int PollSeconds { get; set; } = 2;
    public int LeaseSeconds { get; set; } = 180;
    public int MaxReconciliationPasses { get; set; } = 20;
    public string[] RequiredStrategies { get; set; } = [];
}

public sealed record CreateEmbeddingVersionRequest(string Version, string ModelId, int Dimensions, bool Normalize,
    int ChunkSize, int ChunkOverlap, string ChunkingStrategy = "FixedCharacters",
    string PreprocessingVersion = "TitleContentV1", string DistanceMetric = "Cosine");
public sealed record ReindexRequest(bool Resume = true, bool Cancel = false);
public sealed record ReindexProgress(Guid Id, Guid VersionId, string Status, long Processed, long Skipped,
    long Failed, string CursorId, int Passes, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt, string? Error)
{
    public IReadOnlyList<FailedEmbeddingChunk> FailedChunks { get; init; } = [];
}
public sealed record FailedEmbeddingChunk(string DocumentId, string ChunkId, long SourceRevision, string Error);
public sealed record ReindexLease(Guid Id, Guid VersionId, string TenantId, Guid Owner, string CursorId, int Passes);
public sealed record IndexDocumentSource(string Id, string Title, string Content, string TenantId, long Revision);
public sealed record IndexStamp(long IndexRevision, long CorpusRevision);
public sealed record PreparedEmbedding(string ChunkId, string Content, string ContentHash, float[] Embedding);
public sealed record VersionComparisonRequest(string BaselineVersion, string CandidateVersion, string DatasetId,
    IReadOnlyList<string> Strategies, int TopK = 5);
public sealed record VersionEvaluation(string Version, IndexStamp Stamp, IReadOnlyList<EvaluationReport> Reports);
public sealed record VersionComparisonResult(VersionEvaluation Baseline, VersionEvaluation Candidate);
public sealed class EmbeddingVersionConflictException(string message) : Exception(message);

public interface IEmbeddingIndexStore : IEmbeddingVersionRepository
{
    Task<IReadOnlyList<EmbeddingVersion>> ListAsync(CancellationToken token);
    Task<EmbeddingVersion> CreateAsync(CreateEmbeddingVersionRequest request, CancellationToken token);
    Task<ReindexProgress> QueueAsync(string version, string tenantId, ReindexRequest request, CancellationToken token);
    Task<ReindexProgress?> ProgressAsync(string version, string tenantId, CancellationToken token);
    Task<ReindexLease?> ClaimAsync(Guid owner, int leaseSeconds, CancellationToken token);
    Task<bool> RenewAsync(ReindexLease job, int leaseSeconds, CancellationToken token);
    Task<IReadOnlyList<IndexDocumentSource>> BatchAsync(ReindexLease job, int batchSize, CancellationToken token);
    Task<IReadOnlyDictionary<string, PreparedEmbedding>> ExistingAsync(Guid versionId, string documentId, CancellationToken token);
    Task<bool> CommitAsync(ReindexLease job, IndexDocumentSource document, IReadOnlyList<PreparedEmbedding> chunks, int skipped, CancellationToken token);
    Task FailDocumentAsync(ReindexLease job, IndexDocumentSource document, string chunkId, string error, CancellationToken token);
    Task<bool> FinishPassAsync(ReindexLease job, int maxPasses, CancellationToken token);
    Task EndAsync(ReindexLease job, string status, string? error, CancellationToken token);
    Task AdvanceCursorAsync(ReindexLease job, string cursor, CancellationToken token);
    Task EnsureIndexAsync(EmbeddingProfile profile, CancellationToken token);
    Task<IndexStamp> StampAsync(Guid versionId, CancellationToken token);
    Task SaveEvaluationAsync(Guid versionId, string tenantId, IndexStamp stamp, IReadOnlyList<EvaluationReport> reports, CancellationToken token);
    Task SwitchAsync(string version, string tenantId, bool rollback, IReadOnlyList<string> strategies, CancellationToken token);
    Task<IndexDocumentSource> SaveSourceAsync(IndexDocumentRequest request, string tenantId, CancellationToken token);
}
