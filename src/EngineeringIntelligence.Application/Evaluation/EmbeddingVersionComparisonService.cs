using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class EmbeddingVersionComparisonService(IEmbeddingIndexStore store, IEmbeddingVersionResolver resolver,
    EmbeddingRetrievalContext context, IEvaluationDatasetStore datasets, RetrievalEvaluationService evaluation,
    ITenantContext tenant, IOptions<RetrievalEvaluationOptions> options)
{
    public async Task<VersionComparisonResult> CompareAsync(VersionComparisonRequest request, CancellationToken token)
    {
        if (!context.Enabled) throw new EmbeddingVersionConflictException("Enable embedding versioning after applying its migrations.");
        if (request.BaselineVersion == request.CandidateVersion) throw new ArgumentException("Two distinct versions are required.");
        var dataset = await datasets.LoadDatasetAsync(request.DatasetId, token);
        var baselineProfile = await resolver.GetByVersionAsync(request.BaselineVersion, token);
        var candidateProfile = await resolver.GetByVersionAsync(request.CandidateVersion, token);
        var baseline = await Evaluate(baselineProfile, null);
        var candidate = await Evaluate(candidateProfile, baseline.Reports);
        if (baseline.Stamp.CorpusRevision != candidate.Stamp.CorpusRevision)
            throw new EmbeddingVersionConflictException("Corpus changed between version evaluations; repeat comparison.");
        return new(baseline, candidate);

        async Task<VersionEvaluation> Evaluate(EmbeddingProfile profile, IReadOnlyList<EvaluationReport>? baselines)
        {
            var stamp = await store.StampAsync(profile.VersionId, token);
            using var pin = context.Pin(profile);
            var reports = await evaluation.BenchmarkAsync(new BenchmarkRequest(request.Strategies, request.TopK, dataset.Queries, dataset.Filters), token);
            reports = reports.Select(report => report with { DatasetId = dataset.Id, DatasetVersion = dataset.Version }).ToArray();
            if (baselines is not null) reports = reports.Select(report => report with
            {
                QualityGates = RetrievalQualityGateEvaluator.Evaluate(report, options.Value.QualityGates,
                    baselines.Single(b => string.Equals(b.Strategy, report.Strategy, StringComparison.OrdinalIgnoreCase)))
            }).ToArray();
            await store.SaveEvaluationAsync(profile.VersionId, tenant.TenantId, stamp, reports, token);
            return new(profile.Version, stamp, reports);
        }
    }
}
