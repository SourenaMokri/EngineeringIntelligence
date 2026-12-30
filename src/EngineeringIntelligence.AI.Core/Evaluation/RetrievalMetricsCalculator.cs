namespace EngineeringIntelligence.AI.Core;

public static class RetrievalMetricsCalculator
{
    public static RetrievalMetrics Calculate(
        IReadOnlyList<string> retrievedDocumentIds,
        IReadOnlyList<RelevantDocument> relevantDocuments,
        int topK)
    {
        ArgumentNullException.ThrowIfNull(retrievedDocumentIds);
        ArgumentNullException.ThrowIfNull(relevantDocuments);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(topK);

        if (relevantDocuments.Any(item => item is null ||
                string.IsNullOrWhiteSpace(item.DocumentId) || item.Relevance is < 0 or > 3))
            throw new ArgumentException("Invalid document ID or relevance grade.");

        var relevanceMap = relevantDocuments.ToDictionary(
            item => item.DocumentId, item => item.Relevance, StringComparer.Ordinal);
        var relevantCount = relevanceMap.Values.Count(grade => grade > 0);
        if (relevantCount == 0)
            throw new ArgumentException("At least one relevant document is required.");

        if (retrievedDocumentIds.Any(string.IsNullOrWhiteSpace) ||
            retrievedDocumentIds.Distinct(StringComparer.Ordinal).Count() != retrievedDocumentIds.Count)
            throw new ArgumentException("Retrieved document IDs must be valid and unique.");

        var retrieved = retrievedDocumentIds.Take(topK).ToArray();

        var grades = retrieved.Select(id => relevanceMap.GetValueOrDefault(id, 0)).ToArray();
        var relevantRetrieved = grades.Count(grade => grade > 0);
        double precision = (double)relevantRetrieved / topK;
        double recall = (double)relevantRetrieved / relevantCount;
        double hit = relevantRetrieved > 0 ? 1.0 : 0.0;
        var firstRelevantIndex = Array.FindIndex(grades, grade => grade > 0);
        double reciprocalRank = firstRelevantIndex >= 0 ? 1.0 / (firstRelevantIndex + 1) : 0.0;

        var dcg = CalculateDcg(grades);
        var idealGrades = relevanceMap.Values.OrderByDescending(grade => grade).Take(topK).ToArray();
        var idealDcg = CalculateDcg(idealGrades);
        var ndcg = idealDcg > 0 ? dcg / idealDcg : 0.0;
        return new RetrievalMetrics(precision, recall, hit, reciprocalRank, ndcg);
    }

    private static double CalculateDcg(IReadOnlyList<int> grades)
    {
        double score = 0;
        for (var index = 0; index < grades.Count; index++)
        {
            var gain = Math.Pow(2, grades[index]) - 1;
            var discount = Math.Log2(index + 2);
            score += gain / discount;
        }
        return score;
    }
}
