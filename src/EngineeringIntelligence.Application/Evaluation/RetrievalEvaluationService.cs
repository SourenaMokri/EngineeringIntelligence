using System.Diagnostics;
using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Application;

public sealed class RetrievalEvaluationService(
    IEnumerable<IRetrievalStrategy> strategies,
    IOptions<RetrievalEvaluationOptions> options)
{
    private readonly Dictionary<string, IRetrievalStrategy> _strategies =
        strategies.ToDictionary(strategy => strategy.Name, StringComparer.OrdinalIgnoreCase);
    private readonly RetrievalEvaluationOptions _options = options.Value;

    public Task<EvaluationReport> EvaluateAsync(EvaluationRequest request, CancellationToken cancellationToken)
        => EvaluateCoreAsync(request, null, null, cancellationToken);

    private async Task<EvaluationReport> EvaluateCoreAsync(EvaluationRequest request,
        string? datasetId, string? datasetVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var strategy = Resolve(request.Strategy);
        EvaluationValidation.ValidateQueries(request.Queries, request.TopK, request.Filters, _options);
        var fingerprint = EvaluationValidation.Fingerprint(request.Queries, request.Filters);
        if (request.Baseline is not null)
            RetrievalQualityGateEvaluator.ValidateBaseline(request.Baseline, strategy.Name, request.TopK,
                fingerprint, request.Queries.Count, datasetId, datasetVersion, _options.CandidateCount);
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        var token = timeout.Token;
        using var activity = RetrievalTelemetry.ActivitySource.StartActivity("retrieval.evaluate");
        activity?.SetTag("evaluation.strategy", strategy.Name);
        activity?.SetTag("evaluation.query_count", request.Queries.Count);
        activity?.SetTag("evaluation.top_k", request.TopK);
        var started = Stopwatch.GetTimestamp();
        var status = "success";
        try
        {
            var results = new List<QueryEvaluationResult>();
            foreach (var query in request.Queries)
            {
                token.ThrowIfCancellationRequested();
                var stopwatch = Stopwatch.StartNew();
                var retrievedIds = await strategy.SearchAsync(query.Query, request.TopK, request.Filters, token);
                stopwatch.Stop();
                token.ThrowIfCancellationRequested();
                var topResults = retrievedIds.Distinct(StringComparer.Ordinal).Take(request.TopK).ToArray();
                var metrics = RetrievalMetricsCalculator.Calculate(topResults, query.RelevantDocuments, request.TopK);
                var expectedIds = query.RelevantDocuments.Where(document => document.Relevance > 0)
                    .Select(document => document.DocumentId).ToArray();
                var missingIds = expectedIds.Except(topResults, StringComparer.Ordinal).ToArray();
                var relevanceMap = query.RelevantDocuments.ToDictionary(document => document.DocumentId,
                    document => document.Relevance, StringComparer.Ordinal);
                var matchedIds = topResults.Where(id => relevanceMap.GetValueOrDefault(id) > 0).ToArray();
                results.Add(new QueryEvaluationResult(query.QueryId, query.Query, topResults,
                    expectedIds, missingIds, metrics, stopwatch.Elapsed.TotalMilliseconds)
                {
                    MatchedDocumentIds = matchedIds,
                    RelevanceJudgments = query.RelevantDocuments.ToArray(),
                    RetrievedRelevanceGrades = topResults.Select(id =>
                        new RelevantDocument(id, relevanceMap.GetValueOrDefault(id))).ToArray()
                });
            }
            var summary = new EvaluationSummary(
                results.Average(result => result.Metrics.Precision),
                results.Average(result => result.Metrics.Recall),
                results.Average(result => result.Metrics.Hit),
                results.Average(result => result.Metrics.ReciprocalRank),
                results.Average(result => result.Metrics.Ndcg),
                results.Average(result => result.LatencyMs),
                EvaluationStatistics.Percentile(results.Select(result => result.LatencyMs), 0.95));
            var report = new EvaluationReport(strategy.Name, request.TopK, results.Count, summary, results)
            {
                DatasetFingerprint = fingerprint, DatasetId = datasetId, DatasetVersion = datasetVersion,
                CandidateCount = _options.CandidateCount
            };
            report = report with { QualityGates = RetrievalQualityGateEvaluator.Evaluate(report, _options.QualityGates, request.Baseline) };
            RetrievalTelemetry.RecordQuality(strategy.Name, summary, request.Queries.Count);
            activity?.SetTag("evaluation.ndcg", summary.NdcgAtK);
            activity?.SetTag("evaluation.recall", summary.RecallAtK);
            activity?.SetTag("evaluation.mrr", summary.MrrAtK);
            activity?.SetTag("evaluation.gates_passed", report.QualityGates.Passed);
            activity?.SetStatus(ActivityStatusCode.Ok);
            return report;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            status = "timeout";
            activity?.SetStatus(ActivityStatusCode.Error);
            throw new TimeoutException("Retrieval evaluation exceeded its configured deadline.");
        }
        catch (OperationCanceledException)
        {
            status = "cancelled";
            throw;
        }
        catch (Exception)
        {
            status = "error";
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }
        finally
        {
            RetrievalTelemetry.EvaluationDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("strategy", strategy.Name),
                new KeyValuePair<string, object?>("status", status));
        }
    }

    public Task<IReadOnlyList<EvaluationReport>> BenchmarkAsync(BenchmarkRequest request, CancellationToken cancellationToken)
        => BenchmarkCoreAsync(request, null, null, cancellationToken);

    public async Task<IReadOnlyList<EvaluationReport>> BenchmarkDatasetAsync(DatasetBenchmarkRequest request,
        IEvaluationDatasetStore datasets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateStrategies(request.Strategies);
        EvaluationValidation.ValidateTopK(request.TopK, _options);
        var dataset = await datasets.LoadDatasetAsync(request.DatasetId, cancellationToken);
        if (string.IsNullOrWhiteSpace(dataset.Id) || string.IsNullOrWhiteSpace(dataset.Version)
            || dataset.Id != request.DatasetId)
            throw new ArgumentException("Invalid evaluation dataset identity or version.");
        EvaluationBaseline? baseline = request.BaselineId is null ? null
            : await datasets.LoadBaselineAsync(request.BaselineId, cancellationToken);
        if (baseline is not null && (baseline.SchemaVersion != 1 || baseline.Reports is null || baseline.Reports.Count == 0))
            throw new ArgumentException("Unsupported baseline schema version.");
        return await BenchmarkCoreAsync(new BenchmarkRequest(request.Strategies, request.TopK, dataset.Queries,
            dataset.Filters, baseline?.Reports), dataset.Id, dataset.Version, cancellationToken);
    }

    private async Task<IReadOnlyList<EvaluationReport>> BenchmarkCoreAsync(BenchmarkRequest request,
        string? datasetId, string? datasetVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var names = ValidateStrategies(request.Strategies);
        EvaluationValidation.ValidateQueries(request.Queries, request.TopK, request.Filters, _options);
        var fingerprint = EvaluationValidation.Fingerprint(request.Queries, request.Filters);
        var baselines = new Dictionary<string, EvaluationReport>(StringComparer.OrdinalIgnoreCase);
        if (request.Baselines is not null)
        {
            foreach (var baseline in request.Baselines)
            {
                if (baseline is null || !names.Contains(baseline.Strategy, StringComparer.OrdinalIgnoreCase)
                    || !baselines.TryAdd(baseline.Strategy, baseline))
                    throw new ArgumentException("Baselines must have unique requested strategies.");
                RetrievalQualityGateEvaluator.ValidateBaseline(baseline, baseline.Strategy, request.TopK,
                    fingerprint, request.Queries.Count, datasetId, datasetVersion, _options.CandidateCount);
            }
            if (baselines.Count != names.Length)
                throw new ArgumentException("Supply a baseline report for every requested strategy.");
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        var reports = new List<EvaluationReport>();
        try
        {
            foreach (var name in names)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var evaluation = new EvaluationRequest(name, request.TopK, request.Queries,
                    request.Filters, baselines.GetValueOrDefault(name));
                reports.Add(await EvaluateCoreAsync(evaluation, datasetId, datasetVersion, timeout.Token));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new TimeoutException("Retrieval benchmark exceeded its configured deadline.");
        }
        return reports.OrderByDescending(report => report.Summary.NdcgAtK).ToArray();
    }

    private IRetrievalStrategy Resolve(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !_strategies.TryGetValue(name, out var strategy))
            throw new ArgumentException("Unknown retrieval strategy.");
        return strategy;
    }

    private string[] ValidateStrategies(IReadOnlyList<string> names)
    {
        if (names is null || names.Count < 1 || names.Count > _options.MaxStrategies)
            throw new ArgumentException($"Between 1 and {_options.MaxStrategies} strategies are required.");
        foreach (var name in names) _ = Resolve(name);
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
