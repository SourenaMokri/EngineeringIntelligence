namespace EngineeringIntelligence.Application;

public static class EvaluationStatistics
{
    public static double Percentile(IEnumerable<double> values, double percentile)
    {
        if (!double.IsFinite(percentile) || percentile is <= 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(percentile));
        var sorted = values.OrderBy(value => value).ToArray();
        if (sorted.Length == 0 || sorted.Any(value => !double.IsFinite(value) || value < 0))
            throw new ArgumentException("Percentiles require nonnegative finite observations.");
        var index = (int)Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[index];
    }
}
