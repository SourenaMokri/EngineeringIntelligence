namespace EngineeringIntelligence.Api.Services;

public interface ITokenEstimator
{
    int Estimate(string? text);
}
