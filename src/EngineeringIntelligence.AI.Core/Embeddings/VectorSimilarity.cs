namespace EngineeringIntelligence.AI.Core;

public static class VectorSimilarity
{
    public static double CosineSimilarity(
        ReadOnlySpan<float> vectorA,
        ReadOnlySpan<float> vectorB)
    {
        if (vectorA.IsEmpty || vectorB.IsEmpty)
        {
            throw new ArgumentException("Vectors cannot be empty.");
        }

        if (vectorA.Length != vectorB.Length)
        {
            throw new ArgumentException("Vectors must have the same dimensions.");
        }

        double dotProduct = 0;
        double magnitudeA = 0;
        double magnitudeB = 0;

        for (var i = 0; i < vectorA.Length; i++)
        {
            double a = vectorA[i];
            double b = vectorB[i];

            if (!double.IsFinite(a) || !double.IsFinite(b))
            {
                throw new ArgumentException("Vectors must contain finite values.");
            }

            dotProduct += a * b;
            magnitudeA += a * a;
            magnitudeB += b * b;
        }

        if (magnitudeA == 0 || magnitudeB == 0)
        {
            throw new ArgumentException("Cannot calculate cosine similarity for zero vectors.");
        }

        var similarity = dotProduct / (Math.Sqrt(magnitudeA) * Math.Sqrt(magnitudeB));
        return Math.Clamp(similarity, -1d, 1d);
    }

    public static double CosineDistance(
        ReadOnlySpan<float> vectorA,
        ReadOnlySpan<float> vectorB)
    {
        return 1d - CosineSimilarity(vectorA, vectorB);
    }
}
