using EngineeringIntelligence.AI.Core;

namespace EngineeringIntelligence.Tests;

public sealed class VectorSimilarityTests
{
    [Fact]
    public void IdenticalVectors_ReturnOne()
        => AssertComparison([1, 2, 3], [1, 2, 3], 1);

    [Fact]
    public void OrthogonalVectors_ReturnZero()
        => AssertComparison([1, 0], [0, 1], 0);

    [Fact]
    public void OppositeVectors_ReturnNegativeOne()
        => AssertComparison([1, 0], [-1, 0], -1);

    [Fact]
    public void DifferentMagnitudes_SameDirection_ReturnOne()
        => AssertComparison([1, 2, 3], [10, 20, 30], 1);

    [Fact]
    public void DifferentDimensions_ThrowException()
    {
        float[] a = [1, 2];
        float[] b = [1, 2, 3];
        Assert.Throws<ArgumentException>(() => VectorSimilarity.CosineSimilarity(a, b));
        Assert.Throws<ArgumentException>(() => VectorSimilarity.CosineDistance(a, b));
    }

    [Fact]
    public void ZeroVector_ThrowsException()
    {
        float[] a = [0, 0];
        float[] b = [1, 2];
        Assert.Throws<ArgumentException>(() => VectorSimilarity.CosineSimilarity(a, b));
        Assert.Throws<ArgumentException>(() => VectorSimilarity.CosineDistance(a, b));
    }

    public static TheoryData<float[], float[], double> ValidVectors => new()
    {
        { [1, 0], [1, 1], 1 / Math.Sqrt(2) },
        { [float.MaxValue, float.MaxValue], [float.MaxValue, float.MaxValue], 1 },
        { [float.Epsilon, 0], [float.Epsilon, 0], 1 }
    };

    [Theory]
    [MemberData(nameof(ValidVectors))]
    public void CalculatesSimilarityAndDistance(float[] a, float[] b, double expected)
        => AssertComparison(a, b, expected);

    private static void AssertComparison(float[] a, float[] b, double expected)
    {
        var similarity = VectorSimilarity.CosineSimilarity(a, b);
        Assert.Equal(expected, similarity, precision: 12);
        Assert.Equal(similarity, VectorSimilarity.CosineSimilarity(b, a), precision: 12);
        Assert.Equal(1 - expected, VectorSimilarity.CosineDistance(a, b), precision: 12);
        Assert.InRange(similarity, -1, 1);
    }

    public static TheoryData<float[], float[]> InvalidVectors => new()
    {
        { [], [1] },
        { [1], [] },
        { [1, 2], [0, 0] },
        { [float.NaN], [1] },
        { [1], [float.PositiveInfinity] },
        { [float.NegativeInfinity], [1] }
    };

    [Theory]
    [MemberData(nameof(InvalidVectors))]
    public void RejectsInvalidVectors(float[] a, float[] b)
    {
        Assert.Throws<ArgumentException>(() => VectorSimilarity.CosineSimilarity(a, b));
        Assert.Throws<ArgumentException>(() => VectorSimilarity.CosineDistance(a, b));
    }
}
