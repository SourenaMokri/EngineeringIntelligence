namespace EngineeringIntelligence.Api.Services;

public sealed class CostAwareModelSelector(
    AiCostCalculator calculator)
{
    public string SelectLowestCostModel(
        IEnumerable<string> eligibleModelIds,
        int estimatedInputTokens,
        int estimatedOutputTokens)
    {
        return eligibleModelIds
            .OrderBy(modelId =>
                calculator.Calculate(
                    modelId,
                    estimatedInputTokens,
                    estimatedOutputTokens))
            .FirstOrDefault()
            ?? throw new InvalidOperationException(
                "No eligible AI models found.");
    }
}
