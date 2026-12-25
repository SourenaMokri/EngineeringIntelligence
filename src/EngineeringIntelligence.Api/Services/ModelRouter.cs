using EngineeringIntelligence.Api.Configuration;
using EngineeringIntelligence.Api.Contracts;

namespace EngineeringIntelligence.Api.Services;

public sealed class ModelRouter(
    ModelCatalog catalog,
    RequestClassifier classifier)
{
    public ModelRoutingDecision Route(
        RoutedChatRequest request)
    {
        var complexity = classifier.Classify(request.Message);

        var eligibleModels = catalog
            .GetEligibleModels(request);

        if (eligibleModels.Count == 0)
        {
            throw new NoEligibleModelException(
                "No enabled model supports the requested capabilities.");
        }

        var suitableModels = eligibleModels
            .Where(x => x.QualityTier >= (int)complexity)
            .ToList();

        var degraded = suitableModels.Count == 0;

        if (degraded)
        {
            var highestAvailableTier = eligibleModels
                .Max(x => x.QualityTier);

            suitableModels = eligibleModels
                .Where(x => x.QualityTier == highestAvailableTier)
                .ToList();
        }

        var orderedModels = OrderModels(
            suitableModels,
            request.Strategy);

        var selectedModel = orderedModels.First();

        var fallbackModels = request.AllowFallback
            ? orderedModels.Skip(1).ToList()
            : new List<ModelDefinition>();

        var reason = degraded
            ? $"Requested complexity {complexity} exceeds " +
              $"available quality tiers. Using the highest " +
              $"available eligible tier."
            : $"Selected {selectedModel.Name} for " +
              $"{complexity} complexity using " +
              $"{request.Strategy} strategy.";

        return new ModelRoutingDecision(
            complexity,
            request.Strategy,
            selectedModel,
            fallbackModels,
            reason);
    }

    private static List<ModelDefinition> OrderModels(
        IEnumerable<ModelDefinition> models,
        RoutingStrategy strategy)
    {
        return strategy switch
        {
            RoutingStrategy.LowestCost => models
                .OrderBy(x => x.CostRank)
                .ThenBy(x => x.LatencyRank)
                .ToList(),

            RoutingStrategy.LowestLatency => models
                .OrderBy(x => x.LatencyRank)
                .ThenBy(x => x.CostRank)
                .ToList(),

            RoutingStrategy.HighestQuality => models
                .OrderByDescending(x => x.QualityTier)
                .ThenBy(x => x.CostRank)
                .ToList(),

            _ => models
                .OrderBy(x => x.QualityTier)
                .ThenBy(x => x.CostRank + x.LatencyRank)
                .ToList()
        };
    }
}
