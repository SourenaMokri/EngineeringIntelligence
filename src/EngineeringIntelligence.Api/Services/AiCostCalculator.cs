using EngineeringIntelligence.Api.Configuration;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Api.Services;

public sealed class AiCostCalculator(
    IOptions<AiCostOptions> options)
{
    private readonly AiCostOptions _options = options.Value;

    public ModelPricing GetPricing(string modelId)
    {
        return _options.Models.FirstOrDefault(x =>
            string.Equals(
                x.ModelId,
                modelId,
                StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                $"Pricing is not configured for model {modelId}.");
    }

    public decimal Calculate(
        string modelId,
        int inputTokens,
        int outputTokens)
    {
        var pricing = GetPricing(modelId);

        if (inputTokens < 0 || outputTokens < 0)
        {
            throw new ArgumentOutOfRangeException(
                "Token counts cannot be negative.");
        }

        var inputCost =
            inputTokens * pricing.InputPricePerMillion
            / 1_000_000m;

        var outputCost =
            outputTokens * pricing.OutputPricePerMillion
            / 1_000_000m;

        return inputCost + outputCost;
    }

    public decimal EstimateMaximumCost(
        string modelId,
        int maxOutputTokens)
    {
        var pricing = GetPricing(modelId);

        return Calculate(
            modelId,
            pricing.InputReservationTokens,
            maxOutputTokens);
    }
}
