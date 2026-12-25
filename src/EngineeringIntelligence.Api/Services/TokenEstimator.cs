namespace EngineeringIntelligence.Api.Services;

public sealed class TokenEstimator : ITokenEstimator
{
    public int Estimate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        return (int)Math.Ceiling(text.Length / 4.0);
    }
}
