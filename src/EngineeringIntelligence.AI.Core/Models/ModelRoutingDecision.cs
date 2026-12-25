
namespace EngineeringIntelligence.AI.Core;

public sealed record ModelRoutingDecision(
    RequestComplexity Complexity,
    RoutingStrategy Strategy,
    ModelDefinition SelectedModel,
    IReadOnlyList<ModelDefinition> FallbackModels,
    string Reason);
