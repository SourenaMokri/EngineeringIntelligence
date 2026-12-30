using System.Security.Cryptography;
using System.Text.Json;
using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Application;

public static class EvaluationValidation
{
    public static void ValidateTopK(int topK, RetrievalEvaluationOptions options)
    {
        if (topK < 1 || topK > options.MaxTopK)
            throw new ArgumentException($"TopK must be between 1 and {options.MaxTopK}.");
    }

    public static void ValidateQueries(IReadOnlyList<EvaluationQuery> queries, int topK,
        MetadataFilter? filters, RetrievalEvaluationOptions options)
    {
        ValidateTopK(topK, options);
        if (queries is null || queries.Count < 1 || queries.Count > options.MaxQueries)
            throw new ArgumentException($"Between 1 and {options.MaxQueries} evaluation queries are required.");
        MetadataJson.ValidateFilters(filters);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var query in queries)
        {
            if (query is null || string.IsNullOrWhiteSpace(query.QueryId) || query.QueryId.Length > 200
                || !ids.Add(query.QueryId) || string.IsNullOrWhiteSpace(query.Query) || query.Query.Length > 2000)
                throw new ArgumentException("Queries require unique IDs and question text of 1 to 2000 characters.");
            if (query.RelevantDocuments is null || query.RelevantDocuments.Count > options.MaxRelevantDocuments
                || query.RelevantDocuments.Any(document => document?.DocumentId?.Length > 200))
                throw new ArgumentException("Invalid ground-truth document count or ID length.");
            _ = RetrievalMetricsCalculator.Calculate([], query.RelevantDocuments, topK);
        }
    }

    public static string Fingerprint(IReadOnlyList<EvaluationQuery> queries, MetadataFilter? filters)
    {
        var canonical = new
        {
            evaluationUnit = "document",
            filters,
            queries = queries.OrderBy(query => query.QueryId, StringComparer.Ordinal).Select(query => new
            {
                query.QueryId, query.Query,
                labels = query.RelevantDocuments.OrderBy(document => document.DocumentId, StringComparer.Ordinal)
            })
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
    }
}
