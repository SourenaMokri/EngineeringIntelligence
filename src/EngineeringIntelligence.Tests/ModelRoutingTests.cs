using EngineeringIntelligence.AI.Core;
using Microsoft.Extensions.Options;

namespace EngineeringIntelligence.Tests;

public sealed class ModelRoutingTests
{
    [Theory]
    [InlineData(RoutingStrategy.LowestCost, "cheap")]
    [InlineData(RoutingStrategy.LowestLatency, "fast")]
    [InlineData(RoutingStrategy.HighestQuality, "quality")]
    public void Route_SelectsConfiguredPreferenceAndExcludesDisabledModels(RoutingStrategy strategy, string expected)
    {
        var router = CreateRouter();
        var result = router.Route(new RoutedChatRequest { Message = "hello", Strategy = strategy });
        Assert.Equal(expected, result.SelectedModel.Name);
        Assert.DoesNotContain(result.FallbackModels, x => x.Name == "disabled");
        Assert.DoesNotContain(result.FallbackModels, x => x.Name == result.SelectedModel.Name);
    }

    [Fact]
    public void Route_RespectsCapabilitiesAndFallbackOptOut()
    {
        var result = CreateRouter().Route(new RoutedChatRequest
        {
            Message = "hello",
            RequiresTools = true,
            RequiresImages = true,
            AllowFallback = false
        });
        Assert.Equal("quality", result.SelectedModel.Name);
        Assert.Empty(result.FallbackModels);
    }

    [Theory]
    [InlineData("hello", RequestComplexity.Low)]
    [InlineData("investigate this incident", RequestComplexity.Medium)]
    [InlineData("compare architectures", RequestComplexity.High)]
    public void Classifier_PreservesComplexityRules(string input, RequestComplexity expected)
        => Assert.Equal(expected, new RequestClassifier().Classify(input));

    private static ModelRouter CreateRouter() => new(new ModelCatalog(Options.Create(new ModelRoutingOptions
    {
        Models =
        [
            new ModelDefinition { Name = "cheap", ModelId = "c", Enabled = true, CostRank = 1, LatencyRank = 3, QualityTier = 1 },
            new ModelDefinition { Name = "fast", ModelId = "f", Enabled = true, CostRank = 2, LatencyRank = 1, QualityTier = 1 },
            new ModelDefinition { Name = "quality", ModelId = "q", Enabled = true, CostRank = 3, LatencyRank = 2, QualityTier = 3, SupportsTools = true, SupportsImages = true },
            new ModelDefinition { Name = "disabled", ModelId = "d", Enabled = false, CostRank = 0, LatencyRank = 0, QualityTier = 4 }
        ]
    })), new RequestClassifier());
}
